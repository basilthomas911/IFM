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
namespace Ifm.SnapshotNativeFeedOwner;

/// <summary>Own this object before calling RunAsync: timed-out startup/decoding work remains reachable
/// for authenticated cleanup. It never allocates a new physical budget or a broker authority.</summary>
public sealed class OwnedNativeFeedSession:IAsyncDisposable
{
 readonly NativeFeedOwnedRequest request;readonly AttemptSupervisor owner;readonly CaseAccessSession access;
 readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;readonly ReplayCausalWorkRegistry registry;
 readonly Func<NativeFeedSourceCompositionContext,NativeFeedNormalSourceComposition> composeNormal;NativeFeedNormalSourceComposition? normal;
 readonly EsDailyEffectPolicy effects;readonly EsDailyCanonicalLimits limits;
 readonly Action requireCurrent;readonly Action<StackProcessIdentity> observeNative;Task<VerifiedReplayArchive>? archiveOpening;Task<BacktestingFileReplayProcess>? starting;
 BacktestingFileReplayProcess? native;VerifiedReplayArchive? archive,originalDefinitions;Task<VerifiedReplayArchive>? definitionsOpening;NativeCausalFeedDriver? driver;Task? invocation;int started;Task? cleanup;
 IAsyncEnumerator<ReplayMarketFrame>? reader;Task<bool>? pendingRead;Task? nativeDisposal;
 StackProcessIdentity? observedStartingIdentity;
 readonly List<NativeSourceProcessStart> processStarts=[];
 public NativeSourceProcessStart[] ObservedProcessStarts{get{lock(processStarts)return processStarts.ToArray();}}
 void ObserveStarted(StackProcessIdentity identity){Volatile.Write(ref observedStartingIdentity,identity);lock(processStarts)processStarts.Add(new(identity,"JobAssignedBeforeReadinessRpc",owner.PhysicalTime.GetUtcNow()));observeNative(identity);Fence();}
 public StackProcessIdentity? NativeProcessIdentity=>Volatile.Read(ref observedStartingIdentity)??native?.ProcessIdentity??(starting is{IsCompletedSuccessfully:true}?starting.Result.ProcessIdentity:null);
 public OwnedNativeFeedSession(NativeFeedOwnedRequest request,AttemptSupervisor owner,CaseAccessSession access,
  ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry,
  Func<NativeFeedSourceCompositionContext,NativeFeedNormalSourceComposition> composeNormal,EsDailyEffectPolicy effects,EsDailyCanonicalLimits limits,Action requireCurrent,Action<StackProcessIdentity> observeNative)
 {this.request=request;this.owner=owner;this.access=access;this.clock=clock;this.barrier=barrier;this.registry=registry;
  this.composeNormal=composeNormal;this.effects=effects;this.limits=limits;this.requireCurrent=requireCurrent;this.observeNative=observeNative;}
 public Task<NativeFeedOwnedResult> RunAsync(WorkerPinnedFile rootAdmission,CancellationToken token=default)
 {
  if(Interlocked.Exchange(ref started,1)!=0)throw new InvalidOperationException("FEED.OWNER.ONE_SHOT");
  var run=RunCoreAsync(rootAdmission,token);invocation=run;return run;
 }
 void Fence(){requireCurrent();owner.RequireAdmission();}
 async Task<NativeFeedOwnedResult> RunCoreAsync(WorkerPinnedFile rootAdmission,CancellationToken token)
 {
  Fence();registry.RequireBinding(clock,barrier);
  var capability=SnapshotProfileEffects.Resolve(EsDailyProfile.FeedIntegration,effects,effects.ContentHash,limits);
  if(capability.AllowFinancialCommit)throw new InvalidDataException("FEED.OWNER.FINANCIAL_PERMISSION_FORBIDDEN");
  // The admission pin is a controller-owned artifact. False drafts fail before source I/O or process admission.
  var admissionBytes=await owner.RunIoAsync(async ct=>
  {await using var held=await new CaseAccessFiles(access).OpenImmutableReadAsync("owned-file",rootAdmission.Path,ct);
   if(held.Length is <2 or >65536||held.Length!=rootAdmission.Bytes)throw new InvalidDataException("FEED.OWNER.ADMISSION_BOUND");
   var bytes=new byte[checked((int)held.Length)];await held.ReadExactlyAsync(bytes,ct);
   if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=rootAdmission.Sha256)throw new InvalidDataException("FEED.OWNER.ADMISSION_PIN");return bytes;},token);
  var admission=JsonSerializer.Deserialize<NativeFeedOwnerAdmission>(admissionBytes,new JsonSerializerOptions{UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new InvalidDataException("FEED.OWNER.ADMISSION_NULL");
  NativeFeedOwnerGuards.Require(request,owner,access,clock,barrier,admission,RequestSha256(request));
  NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  access.Require("native-process",request.Executable.Path,"read");access.Require("native-process",request.Executable.Path,"provision");
  access.Require("native-archive",request.Archive.Path,"read");access.Require("owned-file",request.MutableDirectory,"write");
  archive=await owner.RunIoAsync(ct=>archiveOpening=VerifiedReplayArchive.OpenAsync(request.Archive.Path,request.Archive.Bytes,request.Archive.Sha256,ct),token);Fence();
  access.Require("owned-file",request.OriginalDefinitions.Path,"read");access.Require("owned-file",request.PreparedDefinitions.PreparedPath,"read");
  originalDefinitions=await owner.RunIoAsync(ct=>definitionsOpening=VerifiedReplayArchive.OpenAsync(request.OriginalDefinitions.Path,request.OriginalDefinitions.Bytes,request.OriginalDefinitions.Sha256,ct),token);
  native=await owner.RunIoAsync(ct=>starting=Task.Run(()=>new BacktestingFileReplayProcess(request.Executable,request.MutableDirectory,
   request.RunId,request.Generation,request.NativeEpoch,request.Source.ValueDate,request.InitialUtc,
   TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.AdmissionToken,initialSessionEpoch:request.NativeEpoch,lane:1,observedStarted:ObserveStarted),CancellationToken.None),token);
  Fence();if(!native.IsProcessRunning||native.Generation!=request.NativeEpoch||native.SessionEpoch!=request.NativeEpoch||!native.SupportsArchiveWindow)
   throw new InvalidDataException("FEED.OWNER.AUTHENTICATED_NATIVE_CAPABILITY_REQUIRED");
  Fence(); // Actual PID/start/image enters the owning watchdog before source admission.
  var definitions=await owner.RunIoAsync(ct=>Task.Run(()=>ReplayDefinitionPreparation.ReadWithProjectionAsync(native.ProjectDefinition,request.PreparedDefinitions,request.InitialUtc,ct),CancellationToken.None),token);
  var matches=definitions.Definitions.Where(row=>row.Dataset==request.Dataset&&row.RawSymbol==request.ProviderSymbol).Take(2).ToArray();
  if(matches.Length!=1||matches[0].InstrumentId!=request.Source.Instrument||matches[0].PublisherId!=request.Source.Publisher||matches[0].Summary.MinimumPriceIncrement!=request.Source.TickNanounits)
   throw new InvalidDataException("FEED.OWNER.ACTUAL_DEFINITION_MAPPING_MISMATCH");
  var model=await owner.RunIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();return native.ProjectFuture(matches[0],request.Source.Contract,null,true,false);},CancellationToken.None),token);
  if(model.ContractId!=request.Source.Contract||model.Symbol!="ES"||model.Dataset!=request.Dataset||model.Currency!="USD"||model.MultiplierValue!=50||model.TickSize!=.25m||model.SchemaVersion<1||string.IsNullOrWhiteSpace(model.EvidenceId))
   throw new InvalidDataException("FEED.OWNER.ACTUAL_ECONOMICS_MISMATCH");
  var definitionReceipt=new NativeFeedDefinitionObservation(request.OriginalDefinitions,request.PreparedDefinitions,definitions.SourceDefinitions,definitions.FutureDefinitions,
   model.ContractId,matches[0].InstrumentId,matches[0].PublisherId,request.Source.TickNanounits,model.MultiplierValue.Value,model.TickSize.Value);
  await owner.RunIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();native.Register(request.Source.Instrument,request.Source.Publisher,request.Source.Contract,request.Source.TickNanounits,false);native.RegisterSource(request.Source.Source,[request.Source.Instrument]);return true;},CancellationToken.None),token);
  var prefix=ImmutableArray.CreateBuilder<ReplayScheduledInput<ReplayMarketFrame>>();var business=ImmutableArray.CreateBuilder<ReplayScheduledInput<ReplayMarketFrame>>();
  var from=Ns(request.InitialUtc);var to=Ns(request.EndExclusiveUtc);ulong previous=0;long previousAt=0;
  reader=native.ReadReplayMbp10RangeAsync(archive.Input,request.Archive.Path,archive.Length,archive.Sha256,
   request.Dataset,request.Source.Source,new(from,to,request.Source.Instrument,request.Source.Publisher),TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.AdmissionToken).GetAsyncEnumerator(token);
  {
   while(await owner.RunIoAsync(ct=>pendingRead=reader.MoveNextAsync().AsTask(),token))
   {
    Fence();var raw=reader.Current;if(raw.Ordinal<=previous||raw.Ordinal>long.MaxValue||raw.AvailableNs<previousAt||raw.Sequence!=0||raw.Source!=request.Source.Source||raw.Warmup!=0)
     throw new InvalidDataException("FEED.OWNER.ARCHIVE_ORIGINAL_ORDER");
    previous=raw.Ordinal;previousAt=raw.AvailableNs;var target=raw.AvailableNs<Ns(request.BusinessStartUtc)?prefix:business;
    if(target.Count>=(ReferenceEquals(target,prefix)?request.MaximumPrefixFrames:request.MaximumBusinessFrames))throw new InvalidDataException("FEED.OWNER.ARCHIVE_FRAME_BOUND");
    target.Add(new(raw.AvailableNs,raw.EventNs,raw.ReceiveNs,request.Source.SourceId,checked((long)raw.Ordinal),ReplayInputPriority.MarketData,raw));
   }
  }
  await owner.RunIoAsync(async ct=>{await reader.DisposeAsync().AsTask().WaitAsync(ct);return true;},token);reader=null;
  if(prefix.Count==0||business.Count==0)throw new InvalidDataException("FEED.OWNER.ACTUAL_PREFIX_AND_BUSINESS_REQUIRED");
  var sourceReceipt=new NativeFeedArchiveObservation(request.Archive.Path,archive.Length,archive.Sha256,prefix.Count,business.Count,
   prefix[0].Payload.Ordinal,business[^1].Payload.Ordinal,prefix[0].AvailabilityNs,business[^1].AvailabilityNs);
  var deferred=new BoundPublications();driver=new(request.Source,clock,barrier,native,deferred,effects,limits,registry);
  normal=composeNormal(new(request,model,driver.BorrowMarketForReadOnlyComposition(),clock,barrier,registry,native.ProcessIdentity,()=>native.IsProcessRunning));
  driver.BindBusinessScheduler(normal.BusinessScheduler);
  deferred.Bind(normal.Publications);
  var preparation=await owner.RunIoAsync(ct=>Task.Run(()=>driver.PrimeInitializationComponentAsync(prefix.ToImmutable(),request.BusinessStartUtc,ct),CancellationToken.None),token);
  await owner.RunIoAsync(async ct=>{await normal.InitializeNormalSourceAsync(ct);return true;},token);
  await normal.InitializeSourceOwnersAsync(preparation,token);
  Fence();var result=await owner.RunIoAsync(ct=>Task.Run(()=>driver.RunComponentAsync(business.ToImmutable(),request.EndExclusiveUtc,ct),CancellationToken.None),token);
  if(!native.IsProcessRunning)throw new InvalidDataException("FEED.OWNER.NATIVE_EXITED_BEFORE_FINAL_OBSERVATION");
  return new("SP16.OwnedNativeSourceDriver.v1",sourceReceipt,preparation,result,native.ProcessId,request.Executable.Sha256,request.NativeEpoch,definitionReceipt,false);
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
   try{if(normal is not null)await normal.DisposeAsync();}catch(Exception e){failures.Add(e);}
   try{if(pendingRead is{} read)try{await read.WaitAsync(ct);}catch when(read.IsCompleted){_=read.Exception;}
    if(reader is not null)await reader.DisposeAsync().AsTask().WaitAsync(ct);}catch(Exception e){failures.Add(e);}
   if(archiveOpening is{} opening)try{archive=await opening.WaitAsync(ct);}catch when(opening.IsCompleted){_=opening.Exception;}
   if(archive is not null)await archive.DisposeAsync();
   if(definitionsOpening is{} defining)try{originalDefinitions=await defining.WaitAsync(ct);}catch when(defining.IsCompleted){_=defining.Exception;}
   if(originalDefinitions is not null)await originalDefinitions.DisposeAsync();
   if(failures.Count>0)throw new AggregateException("FEED.OWNER.CLEANUP_INCOMPLETE",failures);return true;
  });
 }
 sealed class BoundPublications:INativeFeedPublicationOwner,IReplayProjectionBoundary
 {
  NativeReplayMarketPublicationAdapter? actual;
  public void Bind(NativeReplayMarketPublicationAdapter value){if(Interlocked.CompareExchange(ref actual,value,null)is not null)throw new InvalidOperationException("FEED.NORMAL.PUBLICATIONS_ALREADY_BOUND");}
  NativeReplayMarketPublicationAdapter Actual=>Volatile.Read(ref actual)??throw new InvalidOperationException("FEED.NORMAL.PUBLICATIONS_UNBOUND");
  public bool HasPendingProjection=>Actual.HasPendingProjection;
  public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)=>Actual.FlushProjectionAsync(frame,token);
  public ValueTask DispatchAsync(ReplayScheduledInput<ReplayMarketFrame> original,TomasAI.IFM.Application.MarketData.Rust.Delivery.LivePublication publication,ReplayGeneration generation,ReplayCausalBarrier.Work frame,CancellationToken token)=>Actual.DispatchAsync(original,publication,generation,frame,token);
 }
}
