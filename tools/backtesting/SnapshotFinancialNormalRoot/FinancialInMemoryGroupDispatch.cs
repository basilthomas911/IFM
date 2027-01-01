using System.Collections.Immutable;
using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialInMemoryDispatchReceipt(ImmutableArray<SnapshotTargetInvocation> Targets,TimeSpan PhysicalElapsed,long ProcessAllocatedBytesDelta);
/// <summary>In-memory technical dispatch. Inject the actual shared consumer. No native ACK,
/// business readiness, disk manifest or projection catch-up is required here. Financial permission
/// remains the normal handoff owner's responsibility; this helper grants none.</summary>
public static class FinancialInMemoryGroupDispatch
{
 public static async Task<FinancialInMemoryDispatchReceipt> EvaluateAsync(
  ImmutableArray<EsDailyStrategySnapshot> snapshots,EsDailyClockMapping mapping,string invocationId,
  EsDailyCanonicalLimits limits,IEsDailySnapshotCommandConsumer consumer,CancellationToken token=default)
 {
  ArgumentNullException.ThrowIfNull(consumer);token.ThrowIfCancellationRequested();
  if(snapshots.IsDefault||snapshots.Length!=4||snapshots.Any(s=>s is null)||
   !snapshots.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||
   snapshots.Select(s=>(s.Identity.Namespace,s.Identity.EvaluationScopeId,s.Identity.OriginalTriggerId,s.Identity.GroupId)).Distinct().Count()!=1)
   throw new InvalidDataException("FINANCIAL.ROOT.EXACT_FOUR_TARGET_GROUP_REQUIRED");
  var started=Stopwatch.GetTimestamp();var allocated=GC.GetTotalAllocatedBytes();
  // Encode the entire group before dispatch: representation failure cannot partially admit peers.
  var commands=snapshots.Select(s=>SnapshotSuppliedCommandEncoding.Encode(s,mapping,invocationId,limits).Command).ToArray();
  var pending=commands.Select(InvokeAsync).ToArray();
  var targets=(await Task.WhenAll(pending).ConfigureAwait(false)).ToImmutableArray();
  // Process-wide delta includes concurrent work; it is not per-operator allocation attribution.
  return new(targets,Stopwatch.GetElapsedTime(started),Math.Max(0,GC.GetTotalAllocatedBytes()-allocated));
  async Task<SnapshotTargetInvocation> InvokeAsync(EvaluateEsDailyStrategySnapshotCommand command)
  {
   await consumer.EvaluateAsync(command,token).ConfigureAwait(false);
   return new(command.Snapshot.Identity.EvaluationId,"SharedConsumerCompleted");
  }
 }
}
