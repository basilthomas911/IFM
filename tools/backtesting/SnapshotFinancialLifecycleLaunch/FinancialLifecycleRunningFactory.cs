using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleLaunch;
/// <summary>Ownership is already published by the existing worker control. Wait for the original
/// controller's Running commitment before actual preparation; this grants no business admission.</summary>
public sealed class FinancialLifecycleRunningFactory(IFinancialOwnedCompositionFactory actual):IFinancialOwnedCompositionFactory
{
 public IFinancialWorkerLifetimeBoundary LifetimeBoundary=>actual.LifetimeBoundary;
 public IFinancialOwnedRuntimeAdapters Create(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,IFinancialOwnedWorkerControl control)=>new RunningAdapters(actual.Create(e,profile,owner,control),e,owner);
 sealed class RunningAdapters(IFinancialOwnedRuntimeAdapters actual,FinancialOwnedInvocationEnvelope envelope,AttemptSupervisor owner):IFinancialOwnedRuntimeAdapters
 {
  public FinancialOwnedSubject Subject=>actual.Subject;
  public CaseOwnedResourceObservationScope ObserveOwnedResources()=>actual.ObserveOwnedResources();
  public async Task<FinancialPreparedOwners> PrepareActualOwnersAsync(CancellationToken token)
  {var w=envelope.Worker;var fence=new WorkerReadOnlyControllerFence(w.Subject);while(true){token.ThrowIfCancellationRequested();owner.RequireAdmission();var state=fence.Require(w.ControllerEpoch,w.ControllerId);var current=state["Current"]??throw new InvalidDataException("FINANCIAL.LIFECYCLE.CURRENT_PARENT_REQUIRED");var phase=current["Phase"]?.GetValue<string>();if(current["UserStopRequested"]?.GetValue<bool>()==true)throw new InvalidDataException("FINANCIAL.LIFECYCLE.PARENT_STOPPED_BEFORE_PREPARATION");if(phase=="Running"){fence.Require(w.ControllerEpoch,w.ControllerId,true);break;}if(phase!="Launching")throw new InvalidDataException("FINANCIAL.LIFECYCLE.PARENT_NOT_LAUNCHING_OR_RUNNING");await Task.Delay(25,token);}return await actual.PrepareActualOwnersAsync(token);}
  public Task<WorkerPinnedFile> QualifyActualPreparedOwnersAsync(FinancialPreparedOwners p,CancellationToken t)=>actual.QualifyActualPreparedOwnersAsync(p,t);
  public Task<WorkerV2FinalCut> RunActualLifecycleAsync(IWorkerEpochProtocol c,CancellationToken t)=>actual.RunActualLifecycleAsync(c,t);
  public Task<FinancialSealedSourceCut> SealEntryProducerAndReadActualCutAsync(CancellationToken t)=>actual.SealEntryProducerAndReadActualCutAsync(t);
  public Task SealNewEntriesAsync(WorkerV2FinalCut c,CancellationToken t)=>actual.SealNewEntriesAsync(c,t);
  public Task<FinancialCutReconciliation> DrainExistingFinancialOwnersAsync(WorkerV2FinalCut c,CancellationToken t)=>actual.DrainExistingFinancialOwnersAsync(c,t);
  public Task StopNativeAndClockAfterReconciliationAsync(CancellationToken t)=>actual.StopNativeAndClockAfterReconciliationAsync(t);
  public Task RetainUnresolvedOriginalsAsync(string r,CancellationToken t)=>actual.RetainUnresolvedOriginalsAsync(r,t);
  public Task RetainUnjoinedPhysicalLeaseAsync(FinancialPhysicalLease l,CancellationToken t)=>actual.RetainUnjoinedPhysicalLeaseAsync(l,t);
 }
}
