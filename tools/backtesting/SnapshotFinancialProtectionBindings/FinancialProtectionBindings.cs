using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialProtection;
/// <summary>Explicit opt-in component binding. Does not register services, start an owner, enable a profile or synthesize readiness.</summary>
public static class FinancialProtectionBindings
{
 public static IEsDailySnapshotProtectionAdmission Create(SnapshotFinancialClock clock,Guid runId,Guid generation,
  EsDailyPaperOwner paper,EsDailySessionEntityId sourceSession,Guid sourceJournalEpoch,IEsDailyBoundedOriginalJournalReader originals,int maximumJournalFrames)
 {
  ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(paper);ArgumentNullException.ThrowIfNull(originals);ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumJournalFrames);
  var owner=CreateOwner(clock,runId,generation,paper,sourceSession,sourceJournalEpoch);
  return new CommittedEsDailySnapshotProtectionAdmission(originals,owner,maximumJournalFrames);
 }
 public static IEsDailySnapshotProtectionOwner CreateOwner(SnapshotFinancialClock clock,Guid runId,Guid generation,EsDailyPaperOwner paper,EsDailySessionEntityId sourceSession,Guid sourceJournalEpoch)
 {
  ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(paper);
  return new PaperEsDailySnapshotProtectionOwner(paper,sourceSession,sourceJournalEpoch,token=>{token.ThrowIfCancellationRequested();return ValueTask.FromResult<IEsDailySnapshotFiniteTimerLease?>(new TimerLease(clock,clock.AcquireProtectionLease(runId,generation)));});
 }
 sealed class TimerLease(SnapshotFinancialClock clock,SnapshotFinancialClock.ProtectionLease lease):IEsDailySnapshotFiniteTimerLease
 {
  public TimeProvider Clock=>clock;public IReplayBusinessScheduler Scheduler=>clock;public string ClockDomain=>lease.ClockDomain;
  public int MaximumRegistrations=>lease.MaximumRegistrations;public int MaximumCallbacksPerAdvance=>lease.MaximumCallbacksPerAdvance;
  public void RequireCurrent()=>lease.RequireCurrent();public void Dispose()=>lease.Dispose();
 }
}

