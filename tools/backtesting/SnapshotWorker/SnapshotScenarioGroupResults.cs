using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotWorker;
public sealed record SnapshotScenarioGroupOutcome(bool Evaluated,bool DuplicateSuppressed,string BoundaryKind);
/// <summary>Technical receipts only; duplicate delivery never becomes a new decision or collector effect.</summary>
public sealed class SnapshotScenarioGroupResults(int maximumGroups)
{
 readonly Dictionary<string,string> completed=new(StringComparer.Ordinal);public long EvaluatedGroups{get;private set;}public long DuplicateGroups{get;private set;}
 public SnapshotScenarioGroupOutcome Accept(ImmutableArray<EsDailyStrategySnapshot> snapshots,ImmutableArray<SnapshotTargetInvocation> actual)
 {
  if(maximumGroups is <1 or >4096||snapshots.Length!=4||actual.Length!=4||snapshots.Select(s=>s.Identity.GroupId).Distinct(StringComparer.Ordinal).Count()!=1||snapshots.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())==false)throw new InvalidDataException("SNAPSHOT.SCENARIO.GROUP_RECEIPT_ROSTER");
  var expected=snapshots.Select(s=>s.Identity.EvaluationId).Order(StringComparer.Ordinal).ToArray();if(expected.Distinct(StringComparer.Ordinal).Count()!=4||!actual.Select(r=>r.EvaluationId).Order(StringComparer.Ordinal).SequenceEqual(expected)||actual.Any(r=>r.FailureCategory is not null))throw new InvalidDataException("SNAPSHOT.SCENARIO.GROUP_RECEIPT_IDENTITY_OR_FAILURE");
  var dispositions=actual.Select(r=>r.Disposition).Distinct(StringComparer.Ordinal).ToArray();if(dispositions.Length!=1)throw new InvalidDataException("SNAPSHOT.SCENARIO.MIXED_GROUP_OUTCOME");
  var key=snapshots[0].Identity.GroupId;var fingerprint=string.Join("\n",snapshots.OrderBy(s=>s.Identity.EvaluationId,StringComparer.Ordinal).Select(s=>s.Identity.EvaluationId+":"+s.SnapshotHash));
  if(dispositions[0]=="DuplicateGroupNotDispatched"){
   if(!completed.TryGetValue(key,out var prior)||prior!=fingerprint)throw new InvalidDataException("SNAPSHOT.SCENARIO.UNKNOWN_OR_CONFLICTING_DUPLICATE");DuplicateGroups++;return new(false,true,"DuplicateSnapshotSuppressed");
  }
  if(dispositions[0]!="SharedConsumerCompleted")throw new InvalidOperationException("SNAPSHOT.SCENARIO.TECHNICALLY_INCOMPLETE");
  if(completed.ContainsKey(key))throw new InvalidDataException("SNAPSHOT.SCENARIO.REPEATED_GROUP_EVALUATION");if(completed.Count>=maximumGroups)throw new InvalidOperationException("SNAPSHOT.SCENARIO.GROUP_RESULT_CAPACITY");completed.Add(key,fingerprint);EvaluatedGroups++;return new(true,false,"SnapshotGroup");
 }
}