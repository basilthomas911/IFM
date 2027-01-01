using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
internal sealed class FinancialOwnedExecutionSession(FinancialOwnedSubject subject,string mutableDirectory,AttemptSupervisor owner,SnapshotConsumedPackage package,IWorkerEpochProtocol actualControl,Func<IFinancialOwnedRuntimeAdapters> factory,bool requireLoadedOwner,FinancialProtectionNativeRecipe? protectionNative=null)
{
 internal FinancialPhysicalLease? Scope{get;private set;}
 internal async Task<FinancialOwnedJoinEvidence> ExecuteAsync(CancellationToken caller)
 {
  IFinancialOwnedRuntimeAdapters? adapters=null;FinancialPhysicalLease? physicalScope=null;Task<WorkerV2FinalCut>? established=null;FinancialOwnedJoinEvidence? result=null;string? primary=null;bool joined=false,businessStarted=false;Guid actualProducerEpoch=Guid.Empty;
  using var admission=CancellationTokenSource.CreateLinkedTokenSource(caller,owner.AdmissionToken);
  try{
   adapters=factory();if(requireLoadedOwner)package.RequireLoadedOwner(adapters.GetType().Assembly);if(adapters.Subject!=subject)throw new InvalidDataException("FINANCIAL.OWNED.ADAPTER_SCOPE");
   // The existing resource owner must publish authenticated native identity into this scope immediately at launch, before awaiting readiness.
   physicalScope=new(subject,owner,package,adapters.ObserveOwnedResources);Scope=physicalScope;
   await actualControl.RequireAsync(WorkerEpochEffect.Startup,admission.Token);
   // Preparation owns the complete native/source/financial startup, rather than
   // one bounded IO operation. Its individual IO calls retain their IO budget.
   owner.EnterFixturePreparationPhase();
   var preparation=StartTrackedPreparation(owner,()=>adapters.PrepareActualOwnersAsync(admission.Token),admission.Token);
   var prepared=await preparation.WaitAsync(admission.Token);
   if(requireLoadedOwner){if(protectionNative is null)throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.MANDATORY_RECIPE_REQUIRED");FinancialProtectionNativeResources.ValidatePreparedIdentity(protectionNative,prepared);}
   if(prepared.Subject!=subject||prepared.ActualProducerEpoch==Guid.Empty||!WorkerV2Files.AuthenticateProcess(prepared.NativeProcess))throw new InvalidDataException("FINANCIAL.OWNED.ACTUAL_NATIVE_PREPARATION");
   var observedNative=adapters.ObserveOwnedResources().Processes.SingleOrDefault(p=>p.ProcessId==prepared.NativeProcess.ProcessId&&p.StartedUtcTicks==prepared.NativeProcess.ProcessStartedUtcTicks);
   if(observedNative is null||!observedNative.RequiredAlive||observedNative.ExecutablePath!=prepared.NativeProcess.ExecutablePath||observedNative.ExecutableSha256!=prepared.NativeProcess.ExecutableSha256)throw new InvalidDataException("FINANCIAL.OWNED.NATIVE_PROCESS_NOT_ENFORCED");
   foreach(var pin in new[]{prepared.ActualNativeReadiness,prepared.ActualClockOwnership,prepared.ActualProtectionAdmission,prepared.ActualFinancialScope}){WorkerV2Files.Within(mutableDirectory,pin.Path);WorkerV2Files.Verify(pin);}
   if(actualControl is not IFinancialOwnedWorkerControl financialControl)throw new InvalidDataException("FINANCIAL.OWNED.FINANCIAL_CONTROL_REQUIRED");
   actualProducerEpoch=prepared.ActualProducerEpoch;financialControl.BindActualPreparedOwners(prepared);var actualQualification=await owner.RunIoAsync(ct=>adapters.QualifyActualPreparedOwnersAsync(prepared,ct),admission.Token);financialControl.BindActualRunQualification(actualQualification);await actualControl.RequireAsync(WorkerEpochEffect.PublishReadiness,admission.Token);await financialControl.WaitForInitialStartAsync(admission.Token);businessStarted=true;
   established=StartTrackedLifecycle(owner,()=>adapters.RunActualLifecycleAsync(actualControl,admission.Token),admission.Token);await established.WaitAsync(admission.Token);
  }catch(Exception error){primary=error.ToString();}
  finally{
   try{
    if(adapters is not null&&adapters.Subject==subject){
     // This actual producer operation seals entries atomically BEFORE reading its authentic last applied/committed cut.
     var sealedAndJoined=await FinancialAtomicSeal.SealAndJoinEstablishedAsync(subject,owner,adapters,established);var sealedCut=sealedAndJoined.Seal;
     if(sealedAndJoined.JoinFailure is not null)primary=(primary??"")+"\nEstablishedJoin: "+sealedAndJoined.JoinFailure;
     if(sealedCut.Cut is not null&&businessStarted&&actualControl is IFinancialOwnedWorkerControl sealedControl){sealedControl.ObserveActualEntrySeal(sealedCut);result=await FinancialFinalizationSequence.CloseAndJoinAsync(subject,owner,adapters,sealedCut,actualProducerEpoch,primary,async()=>{if(physicalScope is not null)await physicalScope.StopAndJoinAsync().WaitAsync(owner.CleanupToken);if(actualControl is IFinancialOwnedWorkerControl fc)await fc.StopControlObservationAsync(owner.CleanupToken);});}
     else await owner.RunCleanupAsync(async ct=>{await adapters.RetainUnresolvedOriginalsAsync(primary??"No authenticated sealed final cut",ct);return true;});
    }
   }catch(Exception error){primary=(primary??"")+"\nFinalization: "+error;try{if(adapters is not null)await owner.RunCleanupAsync(async ct=>{await adapters.RetainUnresolvedOriginalsAsync(primary!,ct);return true;});}catch(Exception retention){primary+="\nRetention: "+retention;}}
   finally{
    try{if(physicalScope is not null)await physicalScope.StopAndJoinAsync().WaitAsync(owner.CleanupToken);}catch(Exception error){primary=(primary??"")+"\nMonitorStop: "+error;}
    try{if(actualControl is IFinancialOwnedWorkerControl fc)await fc.StopControlObservationAsync(owner.CleanupToken);}catch(Exception error){primary=(primary??"")+"\nControlStop: "+error;}
    try{joined=await owner.JoinAsync(CancellationToken.None);}catch(Exception error){primary=(primary??"")+"\nPhysicalJoin: "+error;}
    try{if(joined){if(physicalScope is not null)physicalScope.ReleaseAfterActualJoin();else package.Dispose();}
    else if(adapters is not null&&physicalScope is not null)await adapters.RetainUnjoinedPhysicalLeaseAsync(physicalScope,owner.CleanupToken);}
    catch(Exception error){primary=(primary??"")+"\nLeaseClosure: "+error;}
   }
  }
  if(result is null)return new(subject,false,false,false,joined,true,primary??"FINANCIAL.OWNED.NO_ACTUAL_SEALED_CUT",owner.Snapshot(),null);
  return result with{PhysicalJoined=joined,ResourcesRetained=result.ResourcesRetained||!joined,Failure=result.Failure is null?primary:primary is null||result.Failure.StartsWith(primary,StringComparison.Ordinal)?result.Failure:result.Failure+"\nDriver: "+primary,Supervision=owner.Snapshot()};
 }
 internal static Task<WorkerV2FinalCut> StartTrackedLifecycle(AttemptSupervisor owner,Func<Task<WorkerV2FinalCut>> lifecycle,CancellationToken admission)
  => StartTrackedPreparation(owner,lifecycle,admission);
 internal static Task<T> StartTrackedPreparation<T>(AttemptSupervisor owner,Func<Task<T>> preparation,CancellationToken admission)
 {
  ArgumentNullException.ThrowIfNull(owner);ArgumentNullException.ThrowIfNull(preparation);
  // Reserve the SAME actual operation task before invoking any adapter code. An
  // admission wait may be canceled later, but this original task stays owned until
  // the underlying lifecycle physically completes; no proxy cancellation joins it.
  var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  async Task<T> Run()
  {
   await start.Task.ConfigureAwait(false);admission.ThrowIfCancellationRequested();owner.RequireAdmission();
   return await preparation().ConfigureAwait(false);
  }
  var actual=Run();
  try{owner.TrackEstablishedEffect(actual);}catch{start.TrySetCanceled();throw;}
  start.SetResult();return actual;
 }
}
