using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotFinancialOwnedInvocation;

/// <summary>The real CaseController/W04 process boundary must strongly retain this lease, then await an actual disposition.
/// Receiving the lease grants no permission to trade, reconcile, replay, or dispose unresolved effects.</summary>
public interface IFinancialWorkerLifetimeBoundary
{
 Task RetainOriginalWorkerAsync(FinancialWorkerLifetimeLease lease);
}
public sealed class FinancialWorkerLifetimeLease
{
 readonly AttemptSupervisor owner;readonly IFinancialOwnedWorkerControl control;readonly SnapshotConsumedPackage package;
 readonly SemaphoreSlim serial=new(1,1);readonly TaskCompletionSource released=new(TaskCreationOptions.RunContinuationsAsynchronously);
 public FinancialOwnedSubject Subject{get;}
 public bool Released=>released.Task.IsCompletedSuccessfully;
 public SupervisionSnapshot OriginalSupervision=>owner.Snapshot();
 public FinancialWorkerLifetimeLease(FinancialOwnedSubject subject,AttemptSupervisor owner,IFinancialOwnedWorkerControl control,SnapshotConsumedPackage package)
 {
  if(subject.RunId!=owner.Identity.RunId||subject.ControlGeneration!=owner.Identity.Generation||control.RunId!=subject.RunId||control.Generation!=subject.ControlGeneration)
   throw new InvalidDataException("FINANCIAL.LIFETIME.ORIGINAL_SUBJECT_REQUIRED");
  Subject=subject;this.owner=owner;this.control=control;this.package=package;
 }
 public async Task<bool> ReleaseAfterActualJoinAsync()
 {
  await serial.WaitAsync().ConfigureAwait(false);
  try
  {
   if(Released)return true;
   // Joining is independently observed; even a failed attempt can join, but this never changes its outcome.
   if(owner.Snapshot() is{UnjoinedEffects:>0} or{OwnedExpectedWaits:>0} or{UntrackedPhysicalEffects:true})return false;
   await control.StopControlObservationAsync(owner.CleanupToken).ConfigureAwait(false);
   if(owner.Snapshot() is{UnjoinedEffects:>0} or{OwnedExpectedWaits:>0} or{UntrackedPhysicalEffects:true})return false;
   if(control is IAsyncDisposable disposable)await disposable.DisposeAsync().ConfigureAwait(false);
   package.Dispose();owner.Dispose();released.TrySetResult();return true;
  }
  finally{serial.Release();}
 }
 // No timeout turns an unresolved lease into permission for the worker to exit. The authenticated external
 // process boundary still owns the ORIGINAL bounded failure/retention handling. No parent transfer is inferred here.
 public Task WaitForActualReleaseAsync()=>released.Task;
}
