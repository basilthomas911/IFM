using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotNativeFeedDriver;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNativeMappingProbe;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

/// <summary>Own this object before calling RunAsync: timed-out startup/decoding work remains reachable
/// for authenticated cleanup. It never allocates a new physical budget or a broker authority.</summary>
public sealed class OwnedNativeMappingSession:IAsyncDisposable
{
 public const string EmptyHistoryMode="EmptyNativeHistoryForMapping.v1";
 NativeMappingInitializationReceipt? initializationReceipt;
 readonly NativeFeedOwnedRequest request;readonly AttemptSupervisor owner;readonly CaseAccessSession access;
 readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;readonly ReplayCausalWorkRegistry registry;
 ReplayMarketState? observedMarket;NativeMappingEpoch? mapped;
 readonly EsDailyEffectPolicy effects;readonly EsDailyCanonicalLimits limits;
 readonly Action requireCurrent;readonly Action<StackProcessIdentity> observeNative;Task<VerifiedReplayArchive>? archiveOpening;Task<BacktestingFileReplayProcess>? starting;
 BacktestingFileReplayProcess? native;VerifiedReplayArchive? archive,originalDefinitions;Task<VerifiedReplayArchive>? definitionsOpening;NativeCausalFeedDriver? driver;Task? invocation;int started;Task? cleanup;
 IAsyncEnumerator<ReplayMarketFrame>? reader;Task<bool>? pendingRead;Task? nativeDisposal;
 readonly List<Task> actualPhysicalWork=[];
 public Exception? OriginalSourceFailure {get{lock(actualPhysicalWork)return actualPhysicalWork.Select(NativeMappingObservation.OriginalFault).FirstOrDefault(e=>e is not null);}}
 Task<T> IoAsync<T>(Func<CancellationToken,Task<T>> work,CancellationToken token)
  =>NativeMappingObservation.RunOwnedIoAsync(owner,work,task=>{
   lock(actualPhysicalWork){if(actualPhysicalWork.Count>=checked(request.MaximumPrefixFrames+request.MaximumBusinessFrames+32))throw new InvalidOperationException("MAPPING.PHYSICAL_OPERATION_BOUND");actualPhysicalWork.Add(task);}
  },token);
 StackProcessIdentity? observedStartingIdentity;
 readonly List<NativeSourceProcessStart> processStarts=[];
 public NativeSourceProcessStart[] ObservedProcessStarts{get{lock(processStarts)return processStarts.ToArray();}}
 void ObserveStarted(StackProcessIdentity identity){Volatile.Write(ref observedStartingIdentity,identity);lock(processStarts)processStarts.Add(new(identity,"JobAssignedBeforeReadinessRpc",owner.PhysicalTime.GetUtcNow()));observeNative(identity);Fence();}
 public string? PendingRawInput=>mapped?.PendingRawPublicFieldsJson;public string? PendingAppliedWire=>mapped?.PendingAppliedWireFrameBase64;public DateTimeOffset? LastSuccessfulNativeClockUtc=>mapped?.LastSuccessfulNativeClockUtc;
 public BacktestingNativeProcessDiagnostics? NativeDiagnostics=>native?.Diagnostics??(starting is{IsCompletedSuccessfully:true}?starting.Result.Diagnostics:null);
 string currentStage="NotStarted";public string CurrentStage=>Volatile.Read(ref currentStage);
 public StackProcessIdentity? NativeProcessIdentity=>Volatile.Read(ref observedStartingIdentity)??native?.ProcessIdentity??(starting is{IsCompletedSuccessfully:true}?starting.Result.ProcessIdentity:null);
 public OwnedNativeMappingSession(NativeFeedOwnedRequest request,AttemptSupervisor owner,CaseAccessSession access,
  ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry,
  EsDailyEffectPolicy effects,EsDailyCanonicalLimits limits,Action requireCurrent,Action<StackProcessIdentity> observeNative)
 {this.request=request;this.owner=owner;this.access=access;this.clock=clock;this.barrier=barrier;this.registry=registry;
  this.effects=effects;this.limits=limits;this.requireCurrent=requireCurrent;this.observeNative=observeNative;}
 public Task<NativeMappingResult> RunAsync(WorkerPinnedFile rootAdmission,CancellationToken token=default)
 {
  if(Interlocked.Exchange(ref started,1)!=0)throw new InvalidOperationException("FEED.OWNER.ONE_SHOT");
  var run=RunCoreAsync(rootAdmission,token);invocation=run;return run;
 }
 void Fence(){requireCurrent();owner.RequireAdmission();}
 async Task<NativeMappingResult> RunCoreAsync(WorkerPinnedFile rootAdmission,CancellationToken token)
 {
  Fence();registry.RequireBinding(clock,barrier);
  var capability=SnapshotProfileEffects.Resolve(EsDailyProfile.FeedIntegration,effects,effects.ContentHash,limits);
  if(capability.AllowFinancialCommit)throw new InvalidDataException("FEED.OWNER.FINANCIAL_PERMISSION_FORBIDDEN");
  // The admission pin is a controller-owned artifact. False drafts fail before source I/O or process admission.
  var admissionBytes=await IoAsync(async ct=>
  {await using var held=await new CaseAccessFiles(access).OpenImmutableReadAsync("owned-file",rootAdmission.Path,ct);
   if(held.Length is <2 or >65536||held.Length!=rootAdmission.Bytes)throw new InvalidDataException("FEED.OWNER.ADMISSION_BOUND");
   var bytes=new byte[checked((int)held.Length)];await held.ReadExactlyAsync(bytes,ct);
   if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=rootAdmission.Sha256)throw new InvalidDataException("FEED.OWNER.ADMISSION_PIN");return bytes;},token);
  var admission=JsonSerializer.Deserialize<NativeMappingAdmission>(admissionBytes,new JsonSerializerOptions{UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new InvalidDataException("FEED.OWNER.ADMISSION_NULL");
  NativeMappingOwnerGuards.Require(request,owner,access,clock,barrier,admission,RequestSha256(request));
  NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  access.Require("native-process",request.Executable.Path,"read");access.Require("native-process",request.Executable.Path,"provision");
  access.Require("native-archive",request.Archive.Path,"read");access.Require("owned-file",request.MutableDirectory,"write");
  archive=await IoAsync(ct=>archiveOpening=VerifiedReplayArchive.OpenAsync(request.Archive.Path,request.Archive.Bytes,request.Archive.Sha256,ct),token);Fence();
  access.Require("owned-file",request.OriginalDefinitions.Path,"read");access.Require("owned-file",request.PreparedDefinitions.PreparedPath,"read");
  originalDefinitions=await IoAsync(ct=>definitionsOpening=VerifiedReplayArchive.OpenAsync(request.OriginalDefinitions.Path,request.OriginalDefinitions.Bytes,request.OriginalDefinitions.Sha256,ct),token);
  await IoAsync(async ct=>{await NativeMappingFilePreparation.WriteAsync(request,ct);return true;},token);
  Volatile.Write(ref currentStage,"StartingNative");
  native=await IoAsync(ct=>starting=Task.Run(()=>new BacktestingFileReplayProcess(request.Executable,request.MutableDirectory,
   request.RunId,request.Generation,request.NativeEpoch,request.Source.ValueDate,request.InitialUtc,
   TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.AdmissionToken,initialSessionEpoch:request.NativeEpoch,lane:1,observedStarted:ObserveStarted),CancellationToken.None),token);
  Fence();if(!native.IsProcessRunning||native.Generation!=request.NativeEpoch||native.SessionEpoch!=request.NativeEpoch||!native.SupportsArchiveWindow)
   throw new InvalidDataException("FEED.OWNER.AUTHENTICATED_NATIVE_CAPABILITY_REQUIRED");
  Fence(); // Actual PID/start/image enters the owning watchdog before source admission.
  Volatile.Write(ref currentStage,"ProjectingDefinitions");
  var definitions=await IoAsync(ct=>Task.Run(()=>ReplayDefinitionPreparation.ReadWithProjectionAsync(native.ProjectDefinition,request.PreparedDefinitions,request.InitialUtc,ct),CancellationToken.None),token);
  var matches=definitions.Definitions.Where(row=>row.Dataset==request.Dataset&&row.RawSymbol==request.ProviderSymbol).Take(2).ToArray();
  if(matches.Length!=1||matches[0].InstrumentId!=request.Source.Instrument||matches[0].PublisherId!=request.Source.Publisher||matches[0].Summary.MinimumPriceIncrement!=request.Source.TickNanounits)
   throw new InvalidDataException("FEED.OWNER.ACTUAL_DEFINITION_MAPPING_MISMATCH");
  Volatile.Write(ref currentStage,"MappingContractEconomics");
  var model=await IoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();return native.ProjectFuture(matches[0],request.Source.Contract,null,true,false);},CancellationToken.None),token);
  if(model.ContractId!=request.Source.Contract||model.Symbol!="ES"||model.Dataset!=request.Dataset||model.Currency!="USD"||model.MultiplierValue!=50||model.TickSize!=.25m||model.SchemaVersion<1||string.IsNullOrWhiteSpace(model.EvidenceId))
   throw new InvalidDataException("FEED.OWNER.ACTUAL_ECONOMICS_MISMATCH");
  var definitionReceipt=new NativeFeedDefinitionObservation(request.OriginalDefinitions,request.PreparedDefinitions,definitions.SourceDefinitions,definitions.FutureDefinitions,
   model.ContractId,matches[0].InstrumentId,matches[0].PublisherId,request.Source.TickNanounits,model.MultiplierValue.Value,model.TickSize.Value);
  Volatile.Write(ref currentStage,"RegisteringSources");
  await IoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();native.Register(request.Source.Instrument,request.Source.Publisher,request.Source.Contract,request.Source.TickNanounits,false);native.RegisterSource(request.Source.Source,[request.Source.Instrument]);return true;},CancellationToken.None),token);
  Volatile.Write(ref currentStage,"CompletingDeclaredEmptyMappingHistory");
  await IoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();native.CompleteWarmup(request.Source.Instrument);return true;},CancellationToken.None),token);
  initializationReceipt=new(EmptyHistoryMode,0,request.NativeEpoch,request.Source.Instrument,request.InitialUtc,"ActualNativeCompleteWarmupRpcAcknowledged","NotQualified.NoIndicatorOrPreparationModel","NotQualified.NoFinancialAuthority");
  var prefix=ImmutableArray.CreateBuilder<ReplayScheduledInput<ReplayMarketFrame>>();var business=ImmutableArray.CreateBuilder<ReplayScheduledInput<ReplayMarketFrame>>();
  var from=Ns(request.InitialUtc);var to=Ns(request.EndExclusiveUtc);ulong previous=0;long previousAt=0;
  Volatile.Write(ref currentStage,"DecodingOriginalArchive");
  reader=native.ReadReplayMbp10RangeAsync(archive.Input,request.Archive.Path,archive.Length,archive.Sha256,
   request.Dataset,request.Source.Source,new(from,to,request.Source.Instrument,request.Source.Publisher),TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.AdmissionToken).GetAsyncEnumerator(token);
  {
   while(await IoAsync(ct=>pendingRead=reader.MoveNextAsync().AsTask(),token))
   {
    Fence();var raw=reader.Current;if(raw.Ordinal<=previous||raw.Ordinal>long.MaxValue||raw.AvailableNs<previousAt||raw.Sequence!=0||raw.Source!=request.Source.Source||raw.Warmup!=0)
     throw new InvalidDataException("FEED.OWNER.ARCHIVE_ORIGINAL_ORDER");
    previous=raw.Ordinal;previousAt=raw.AvailableNs;var target=raw.AvailableNs<Ns(request.BusinessStartUtc)?prefix:business;
    if(target.Count>=(ReferenceEquals(target,prefix)?request.MaximumPrefixFrames:request.MaximumBusinessFrames))throw new InvalidDataException("FEED.OWNER.ARCHIVE_FRAME_BOUND");
    target.Add(new(raw.AvailableNs,raw.EventNs,raw.ReceiveNs,request.Source.SourceId,checked((long)raw.Ordinal),ReplayInputPriority.MarketData,raw));
   }
  }
  await IoAsync(async ct=>{await reader.DisposeAsync().AsTask().WaitAsync(ct);return true;},token);reader=null;
  if(prefix.Count==0||business.Count==0)throw new InvalidDataException("FEED.OWNER.ACTUAL_PREFIX_AND_BUSINESS_REQUIRED");
  var sourceReceipt=new NativeFeedArchiveObservation(request.Archive.Path,archive.Length,archive.Sha256,prefix.Count,business.Count,
   prefix[0].Payload.Ordinal,business[^1].Payload.Ordinal,prefix[0].AvailabilityNs,business[^1].AvailabilityNs);
  observedMarket=new(clock,barrier,request.Source.ValueDate,[new(request.Source.Contract,request.Source.Instrument,request.Source.Publisher,MarketDataLane.FuturesGlbx)],new TerminalSink());
  mapped=new(native,()=>observedMarket.CaptureReadCut(),request.Source.MaximumFrames,request.Source.Contract);
  driver=new(request.Source,clock,barrier,mapped,new ViewOwner(observedMarket,mapped),effects,limits,registry);
  var inputs=prefix.ToImmutable().AddRange(business.ToImmutable());
  Volatile.Write(ref currentStage,"DrivingApplyAndAck");
  var result=await IoAsync(ct=>Task.Run(()=>driver.RunComponentAsync(inputs,request.EndExclusiveUtc,ct),CancellationToken.None),token);
  Fence();if(!native.IsProcessRunning||mapped.Receipts.Length!=inputs.Length)throw new InvalidDataException("MAPPING.ALL_ORIGINAL_ACKS_AND_NATIVE_ALIVE_REQUIRED");
  var checkpoints=new ulong[]{1407,1469,1471};if(checkpoints.Any(o=>mapped.Receipts.Count(x=>x.OriginalRawOrdinal==o)!=1))throw new InvalidDataException("MAPPING.REQUIRED_ORIGINAL_RAW_CUTS_ABSENT");
  return new("SP16.ActualNativeMappingOnly.v1",sourceReceipt,result,mapped.Receipts,native.ProcessIdentity,request.Executable.Sha256,request.NativeEpoch,definitionReceipt,initializationReceipt,false,false,false);

 }
 static long Ns(DateTimeOffset value)=>checked((value.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
 public static string RequestSha256(NativeFeedOwnedRequest value)=>Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
 public ValueTask DisposeAsync()=>new(cleanup??=CleanupAsync());
 async Task CleanupAsync()
 {
  owner.SealAdmission("FEED.OWNER.CLEANUP");
  // Cleanup uses the original owner's reserved cleanup budget, never the expired admission token.
  await owner.RunCleanupAsync(async ct=>
  {
   if(invocation is{} active)try{await active.WaitAsync(ct);}catch when(active.IsCompleted){_=active.Exception;}
   if(starting is{} start)try{native=await start.WaitAsync(ct);}catch when(start.IsCompleted){_=start.Exception;}
   var failures=new List<Exception>();
   try{if(driver is not null&&!await driver.JoinOutstandingAsync(ct))failures.Add(new InvalidOperationException("FEED.OWNER.SOURCE_WORK_UNJOINED"));}catch(Exception e){failures.Add(e);}
   try{if(native is not null){nativeDisposal=native.DisposeAsync().AsTask();await nativeDisposal.WaitAsync(ct);}}catch(Exception e){failures.Add(e);}
   observedMarket?.Dispose();
   try{if(pendingRead is{} read)try{await read.WaitAsync(ct);}catch when(read.IsCompleted){_=read.Exception;}
    if(reader is not null)await reader.DisposeAsync().AsTask().WaitAsync(ct);}catch(Exception e){failures.Add(e);}
   if(archiveOpening is{} opening)try{archive=await opening.WaitAsync(ct);}catch when(opening.IsCompleted){_=opening.Exception;}
   if(archive is not null)await archive.DisposeAsync();
   if(definitionsOpening is{} defining)try{originalDefinitions=await defining.WaitAsync(ct);}catch when(defining.IsCompleted){_=defining.Exception;}
   if(originalDefinitions is not null)await originalDefinitions.DisposeAsync();
   if(failures.Count>0)throw new AggregateException("FEED.OWNER.CLEANUP_INCOMPLETE",failures);return true;
  });
 }
 sealed class TerminalSink:IReplayPublicationSink
 {public ValueTask DispatchAsync(LivePublication p,ReplayGeneration g,ReplayCausalBarrier.Work f,CancellationToken t){t.ThrowIfCancellationRequested();return ValueTask.CompletedTask;}}
 sealed class ViewOwner(ReplayMarketState actual,NativeMappingEpoch mapped):INativeFeedPublicationOwner
 {public async ValueTask DispatchAsync(ReplayScheduledInput<ReplayMarketFrame> input,LivePublication p,ReplayGeneration g,ReplayCausalBarrier.Work f,CancellationToken t){await actual.DispatchAsync(p,g,f,t);mapped.ObserveDispatchedPublication();}}
}
public sealed record NativeMappingResult(string Scope,NativeFeedArchiveObservation Archive,NativeFeedDriverReceipt Driver,MappingAcknowledgment[] Acknowledgments,StackProcessIdentity ActualNativeProcess,string ExecutableSha256,Guid NativeEpoch,NativeFeedDefinitionObservation Definitions,NativeMappingInitializationReceipt? Initialization,bool StrategyEvaluated,bool FinancialLifecycleExecuted,bool FullFeedIntegrationQualified);

public sealed record NativeMappingInitializationReceipt(string DeclaredMode,int HistoricalInputCount,Guid NativeEpoch,uint Instrument,DateTimeOffset NativeClockUtc,string NativePublicationPhaseReceipt,string IndicatorAndPreparationReadiness,string FinancialReadiness);
