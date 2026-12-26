using Ifm.SnapshotNormalQualification;
using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseResources;
namespace Ifm.FinancialPretradeInfrastructure;

/// <summary>Uses the controller's existing reset budget; never joins its own enclosing reset effect.</summary>
public sealed class FinancialPretradeAdministrativeMonitor : IDisposable,IAsyncDisposable
{
 readonly ControlBudget budget;readonly FinancialPretradeOwnedProcessSampler sampler;readonly ResourceWatchdog watchdog;IDisposable? monitor;bool joined;
 FinancialPretradeAdministrativeMonitor(ControlBudget budget){this.budget=budget;sampler=new(TimeSpan.FromSeconds(Math.Min(5,budget.Owner.Profile.IoSeconds)));watchdog=new(budget.Owner);}
 public static FinancialPretradeAdministrativeMonitor Start(IControlSupervision supervision,ControlAttemptAddress address,Func<CaseOwnedResourceObservationScope> readScope)
 {
  if(address.EffectOperationId is not{} operation||operation==Guid.Empty)throw new InvalidDataException("NORMAL.ADMIN.EXACT_RESET_OPERATION_REQUIRED");
  var budget=supervision.FindAdministrativeReset(operation)??throw new InvalidDataException("NORMAL.ADMIN.ORIGINAL_RESET_BUDGET_REQUIRED");
  if(budget.Identity.StartOperationId!=operation||budget.Identity.RunId!=address.RunId||budget.Identity.Generation!=address.Generation)throw new InvalidDataException("NORMAL.ADMIN.RESET_BUDGET_SUBJECT");
  budget.Owner.RequireAdmission();var owner=WorkerV2Files.CurrentProcess();var result=new FinancialPretradeAdministrativeMonitor(budget);
  (IReadOnlyList<OwnedProcessIdentity>,IReadOnlyList<OwnedDiskScope>,long) Scope(){var scope=readScope();if(scope.RunId!=address.RunId||scope.Generation!=address.Generation)throw new InvalidDataException("NORMAL.ADMIN.OBSERVATION_SUBJECT");return(result.sampler.Read(scope,[owner]),scope.DiskScopes,scope.RemainingMandatoryOriginalBytes);}
  try{var initial=Scope();result.watchdog.SampleResources(initial.Item1,initial.Item2,initial.Item3);result.monitor=result.watchdog.BeginMonitoringResources(Scope);budget.RegisterMonitor(result);return result;}
  catch{result.monitor?.Dispose();result.sampler.Dispose();throw;}
 }
 public object Evidence=>new{OperationId=budget.Identity.StartOperationId,budget.Identity.RunId,budget.Identity.Generation,budget.Identity.HardDeadlineUtc,Stopped=monitor is null,MonitorCallbacksJoined=joined,watchdog.LastSample,watchdog.LastEstimate,watchdog.SampleFailures};
 public void Dispose()=>Interlocked.Exchange(ref monitor,null)?.Dispose();
 public async ValueTask DisposeAsync()
 {
  Dispose();var elapsed=Stopwatch.StartNew();
  // MonitorLease registers each active callback as an expected physical wait BEFORE
  // accepting Dispose. No new callback can register after the stop above.
  while(budget.Owner.Snapshot().OwnedExpectedWaits>0)
  {
   if(elapsed.Elapsed>=TimeSpan.FromSeconds(budget.Owner.Profile.JoinSeconds)||budget.Owner.CleanupToken.IsCancellationRequested){budget.Owner.FailResource("SUPERVISION.ADMIN_MONITOR_UNJOINED");throw new SupervisionException("SUPERVISION.ADMIN_MONITOR_UNJOINED");}
   await Task.Delay(5).ConfigureAwait(false);
  }
  joined=true;sampler.Dispose();
 }
}
