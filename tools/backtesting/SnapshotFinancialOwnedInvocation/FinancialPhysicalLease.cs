using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Strongly owned package/image leases. A failed join transfers this object to the existing resource owner, never Dispose-on-return.</summary>
public sealed class FinancialPhysicalLease
{
 readonly AttemptSupervisor owner;readonly SnapshotConsumedPackage package;readonly NormalAuditOwnedProcessSampler sampler;readonly object monitorGate=new();IDisposable? monitor,stoppingMonitor;Task? monitorJoin;bool released;
 public FinancialOwnedSubject Subject{get;}public bool Stopped=>monitor is null;public bool Released=>released;
 public FinancialPhysicalLease(FinancialOwnedSubject subject,AttemptSupervisor owner,SnapshotConsumedPackage package,Func<CaseOwnedResourceObservationScope> observe)
 {
  Subject=subject;this.owner=owner;this.package=package;sampler=new(TimeSpan.FromSeconds(Math.Min(5,owner.Profile.IoSeconds)));var worker=WorkerV2Files.CurrentProcess();var watch=new ResourceWatchdog(owner);
  (IReadOnlyList<OwnedProcessIdentity>,IReadOnlyList<OwnedDiskScope>,long) Read(){var scope=observe();if(scope.RunId!=subject.RunId||scope.Generation!=subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.OWNED.OBSERVATION_SCOPE");return(sampler.Read(scope,[worker]),scope.DiskScopes,scope.RemainingMandatoryOriginalBytes);}
  try{var initial=Read();watch.SampleResources(initial.Item1,initial.Item2,initial.Item3);owner.RequireAdmission();monitor=watch.BeginMonitoringResources(Read);}
  catch{sampler.Dispose();throw;}
 }
 public void Stop(){lock(monitorGate){if(monitor is{} active){monitor=null;stoppingMonitor=active;active.Dispose();}}}
 public Task StopAndJoinAsync()
 {
  lock(monitorGate){Stop();return monitorJoin??=stoppingMonitor is IAsyncDisposable actual?actual.DisposeAsync().AsTask():stoppingMonitor is null?Task.CompletedTask:Task.FromException(new InvalidOperationException("FINANCIAL.OWNED.ASYNC_MONITOR_JOIN_REQUIRED"));}
 }
 public void ReleaseAfterActualJoin()
 {
  Stop();if(owner.Snapshot() is{UnjoinedEffects:>0} or{OwnedExpectedWaits:>0})throw new InvalidOperationException("FINANCIAL.OWNED.UNJOINED_LEASE_RELEASE_FORBIDDEN");
  if(released)return;released=true;sampler.Dispose();package.Dispose();
 }
}
