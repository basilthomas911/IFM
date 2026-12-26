using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotFinancialNativeSession;

/// <summary>Retains the real child and verified archives before normal financial startup.
/// Explicit empty book warmup grants neither indicator nor financial readiness.</summary>
public sealed partial class FinancialNativeSessionOwner
{
 readonly FinancialOwnedInvocationEnvelope envelope;readonly FinancialProtectionNativeRecipe recipe;
 readonly NativeFeedOwnedRequest request;readonly SnapshotRuntimeProfileBinding profile;readonly SnapshotFinancialClock clock;
 readonly AttemptSupervisor owner;readonly FinancialOwnedWorkerControl control;readonly CaseAccessSession access;
 Task<BacktestingFileReplayProcess>? starting;Task<VerifiedReplayArchive>? opening,definitionsOpening;
 VerifiedReplayArchive? archive,definitions;BacktestingFileReplayProcess? native;IAsyncEnumerator<ReplayMarketFrame>? reader;
 Task<bool>? pendingRead;Task<FinancialNativePreparedSession>? preparation;StackProcessIdentity? actualIdentity;
 readonly List<NativeSourceProcessStart> processStarts=[];FinancialNativePreparedSession? prepared;
 public StackProcessIdentity? NativeProcessIdentity=>Volatile.Read(ref actualIdentity);
 public NativeSourceProcessStart[] ObservedProcessStarts{get{lock(processStarts)return processStarts.ToArray();}}
 public BacktestingFileReplayProcess ActualNative=>native??throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_CHILD_NOT_PREPARED");
 public FinancialNativePreparedSession Prepared=>prepared??throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_SOURCE_NOT_PREPARED");
 public FinancialNativeSessionOwner(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding profile,
  FinancialProtectionNativeRecipe recipe,NativeFeedOwnedRequest request,SnapshotFinancialClock clock,AttemptSupervisor originalOwner,
  FinancialOwnedWorkerControl actualControl,CaseAccessSession access)
 {
  FinancialNativeSessionGuards.Require(envelope.Subject,recipe,request,clock.GetTimestamp(),envelope.Worker.MutableDirectory);
  if(clock.RunId!=envelope.Subject.RunId||clock.Generation!=envelope.Subject.ClockGeneration||actualControl.RunId!=envelope.Subject.RunId||
   actualControl.Generation!=envelope.Subject.ControlGeneration||originalOwner.Identity.RunId!=envelope.Subject.RunId||
   originalOwner.Identity.Generation!=envelope.Subject.ControlGeneration||access.Subject.RunId!=envelope.Subject.RunId||access.Subject.Generation!=envelope.Subject.ControlGeneration)
   throw new InvalidDataException("FINANCIAL.NATIVE.ORIGINAL_CONTROL_CLOCK_AND_PHYSICAL_OWNER_REQUIRED");
  this.envelope=envelope;this.profile=profile;this.recipe=recipe;this.request=request;this.clock=clock;owner=originalOwner;control=actualControl;this.access=access;
 }
 async Task<T> StartupIoAsync<T>(Func<CancellationToken,Task<T>> action,CancellationToken token,string stage="NativeStartup")
 {
  try{
   await control.RequireAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
   var result=await owner.RunIoAsync(action,token).ConfigureAwait(false);
   await control.RequireAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);return result;
  }catch(Exception failure){
   try{WorkerV2Files.WriteImmutable(WorkerV2Files.Within(envelope.Worker.MutableDirectory,Path.Combine(envelope.Worker.ProtocolDirectory,"native-startup-failure-"+stage+".json")),new{Contract="FinancialNativeStartupFailure.v1",Stage=stage,Subject=envelope.Subject,Failure=failure.ToString(),CallerCancelled=token.IsCancellationRequested,AdmissionCancelled=owner.AdmissionToken.IsCancellationRequested,Supervision=owner.Snapshot(),ActualNative=NativeProcessIdentity,OriginalsRetained=true});}catch(Exception evidence){failure.Data["OriginalStartupDiagnosticWriteFailure"]=evidence.ToString();}throw;
  }
 }
 void ObserveStarted(StackProcessIdentity actual)
 {
  Volatile.Write(ref actualIdentity,actual);lock(processStarts)processStarts.Add(new(actual,"JobAssignedBeforeReadinessRpc",owner.PhysicalTime.GetUtcNow()));
  control.RequireAsync(WorkerEpochEffect.Startup,owner.AdmissionToken).GetAwaiter().GetResult();
 }
 public Task<FinancialNativePreparedSession> PrepareActualNativeAsync(CancellationToken token)
 {lock(processStarts){if(preparation is not null)throw new InvalidOperationException("FINANCIAL.NATIVE.ONE_PREPARATION_ONLY");return preparation=PrepareCoreAsync(token);}}
 async Task<FinancialNativePreparedSession> PrepareCoreAsync(CancellationToken token)
 {
  control.RequireStartupQualification(profile);FinancialOwnedEnvelope.Validate(envelope);
  FinancialNativeSessionGuards.Require(envelope.Subject,recipe,request,clock.GetTimestamp(),envelope.Worker.MutableDirectory);
  var policy=await StartupIoAsync(ct=>
  {
   ct.ThrowIfCancellationRequested();var pin=recipe.InitializationPolicy;
   if(pin.Bytes is <1 or >65536)throw new InvalidDataException("FINANCIAL.NATIVE.INITIALIZATION_POLICY_BOUND");
   var bytes=WorkerV2Files.Read(pin.Path,65536);
   if(bytes.LongLength!=pin.Bytes||WorkerV2Files.Hash(bytes)!=pin.Sha256)throw new InvalidDataException("FINANCIAL.NATIVE.INITIALIZATION_POLICY_PIN");
   WorkerV2Files.RejectDuplicateProperties(bytes);
   return Task.FromResult(JsonSerializer.Deserialize<FinancialNativeBookInitialization>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.NATIVE.INITIALIZATION_POLICY_REQUIRED"));
  },token).ConfigureAwait(false);FinancialNativeSessionGuards.RequireInitialization(policy,envelope.Subject);
  NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  await StartupIoAsync(ct=>{ct.ThrowIfCancellationRequested();FinancialNativeWorkingDirectory.Prepare(envelope.Worker.MutableDirectory,request.MutableDirectory);return Task.FromResult(true);},token).ConfigureAwait(false);
  archive=await StartupIoAsync(ct=>opening=VerifiedReplayArchive.OpenAsync(request.Archive.Path,request.Archive.Bytes,request.Archive.Sha256,ct,bytes=>owner.ObserveProgress("NativeArchiveVerifiedBytes",bytes)),token,"SourceArchive").ConfigureAwait(false);
  definitions=await StartupIoAsync(ct=>definitionsOpening=VerifiedReplayArchive.OpenAsync(request.OriginalDefinitions.Path,request.OriginalDefinitions.Bytes,request.OriginalDefinitions.Sha256,ct,bytes=>owner.ObserveProgress("NativeDefinitionsVerifiedBytes",bytes)),token,"OriginalDefinitions").ConfigureAwait(false);
  try{
  native=await StartupIoAsync(ct=>starting=Task.Run(()=>new BacktestingFileReplayProcess(request.Executable,request.MutableDirectory,
   request.RunId,request.Generation,recipe.WorkerGeneration,request.Source.ValueDate,clock.GetUtcNow(),
   TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.CleanupToken,recipe.NativeTradeEpoch,1,ObserveStarted),CancellationToken.None),token).ConfigureAwait(false);
  }catch(Exception waitFailure){
   var diagnostic=FinancialNativeConstructorFailure.Capture(envelope.Subject,request.MutableDirectory,starting,waitFailure,token.IsCancellationRequested,owner.AdmissionToken.IsCancellationRequested,owner.Snapshot());
   try{var path=WorkerV2Files.Within(envelope.Worker.MutableDirectory,Path.Combine(envelope.Worker.ProtocolDirectory,"native-constructor-failure.json"));WorkerV2Files.WriteImmutable(path,diagnostic);}catch(Exception evidence){waitFailure.Data["OriginalConstructorDiagnosticWriteFailure"]=evidence.ToString();}
   throw;
  }
  if(!native.IsProcessRunning||native.Generation!=recipe.WorkerGeneration||native.SessionEpoch!=recipe.NativeTradeEpoch||!native.SupportsArchiveWindow)
   throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_CHILD_IDENTITY_AND_CAPABILITY_REQUIRED");
  var projected=await StartupIoAsync(ct=>Task.Run(()=>ReplayDefinitionPreparation.ReadWithProjectionAsync(native.ProjectDefinition,request.PreparedDefinitions,clock.GetUtcNow(),ct),CancellationToken.None),token).ConfigureAwait(false);
  var matches=projected.Definitions.Where(x=>x.Dataset==request.Dataset&&x.RawSymbol==request.ProviderSymbol).Take(2).ToArray();
  if(matches.Length!=1||matches[0].InstrumentId!=request.Source.Instrument||matches[0].PublisherId!=request.Source.Publisher||matches[0].Summary.MinimumPriceIncrement!=request.Source.TickNanounits)
   throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_DEFINITION_MAPPING_REQUIRED");
  var model=await StartupIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();return native.ProjectFuture(matches[0],request.Source.Contract,null,true,false);},CancellationToken.None),token).ConfigureAwait(false);
  if(model.ContractId!=envelope.Subject.Contract||model.Symbol!="ES"||model.Currency!="USD"||model.MultiplierValue!=50||model.TickSize!=.25m||string.IsNullOrWhiteSpace(model.EvidenceId))
   throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_FUTURES_ECONOMICS_REQUIRED");
  await StartupIoAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();native.Register(request.Source.Instrument,request.Source.Publisher,request.Source.Contract,request.Source.TickNanounits,false);native.RegisterSource(request.Source.Source,[request.Source.Instrument]);native.CompleteWarmup(request.Source.Instrument);return true;},CancellationToken.None),token).ConfigureAwait(false);
  var inputs=await ReadActualOriginalsAsync(token).ConfigureAwait(false);
  var identity=native.ProcessIdentity;var process=new WorkerProcessIdentity(identity.ProcessId,identity.StartedUtcTicks,identity.ExecutablePath,request.Executable.Sha256);
  if(!WorkerV2Files.AuthenticateProcess(process))throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_AUTHENTICATED_CHILD_REQUIRED");
  var observation=new NativeFeedDefinitionObservation(request.OriginalDefinitions,request.PreparedDefinitions,projected.SourceDefinitions,projected.FutureDefinitions,
   model.ContractId,request.Source.Instrument,request.Source.Publisher,request.Source.TickNanounits,model.MultiplierValue.Value,model.TickSize.Value);
  return prepared=new(process,model,observation,inputs,policy,"ActualNativeCompleteWarmupRpcAcknowledged_BookOnly");
 }
}
