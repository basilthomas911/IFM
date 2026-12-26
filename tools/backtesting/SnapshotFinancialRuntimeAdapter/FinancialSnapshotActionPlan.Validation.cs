using System.Collections.Immutable;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialRuntimeAdapter;
public sealed partial class FinancialSnapshotActionPlan
{
 public static FinancialSnapshotActionPlan Validate(FinancialSnapshotActionTape tape,FinancialOwnedSubject subject,
  WorkerPinnedFile snapshotCase,WorkerPinnedFile rawSource,int maximumRawFrames,ImmutableArray<EsDailyStrategySnapshot> snapshots)
 {
  if(tape.Version!=1||tape.Contract!="FinancialSnapshotActionTape.v1"||tape.Classification is not("SyntheticControlled" or "RecordedHistorical")||
   tape.Subject!=subject||subject.RunId==Guid.Empty||subject.ControlGeneration<=0||subject.ClockGeneration==Guid.Empty||
   subject.SourceJournalEpoch==Guid.Empty||tape.SnapshotCase!=snapshotCase||tape.OriginalRawSource!=rawSource||
   maximumRawFrames is <1 or >1000000||tape.Actions.IsDefaultOrEmpty||tape.Actions.Length>MaximumActions||snapshots.IsDefaultOrEmpty)
   throw new InvalidDataException("FINANCIAL.TAPE.EXACT_SOURCE_INPUTS_REQUIRED");
  var groups=snapshots.GroupBy(s=>s.Identity.GroupId).ToDictionary(g=>g.Key,g=>g.OrderBy(s=>s.Identity.StrategyCode).ToImmutableArray(),StringComparer.Ordinal);
  var ids=new HashSet<Guid>();var seenGroups=new HashSet<string>(StringComparer.Ordinal);var prepared=ImmutableArray.CreateBuilder<FinancialSnapshotAction>();
  long ordinal=0,available=0;int sequence=-1;
  foreach(var action in tape.Actions){
   if(action.ActionId==Guid.Empty||!ids.Add(action.ActionId)||action.OriginalRawOrdinal<ordinal||action.OriginalRawOrdinal>maximumRawFrames||
    action.OriginalRawOrdinal<=0||action.SourceAvailableNs<available||action.SourceAvailableNs<=0||action.ActionSequence<0||
    action.OriginalRawOrdinal==ordinal&&action.ActionSequence<=sequence||action.TriggerKind!="ExplicitSnapshotCaseAction"||
    string.IsNullOrWhiteSpace(action.GroupId)||!seenGroups.Add(action.GroupId)||!groups.TryGetValue(action.GroupId,out var group))
    throw new InvalidDataException("FINANCIAL.TAPE.ORDER_IDENTITY_OR_EXPLICIT_ACTION_REQUIRED");
   if(group.Length!=4||!group.Select(s=>s.Identity.StrategyCode).SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||
    group.Select(s=>(s.Identity.Namespace,s.Identity.EvaluationScopeId,s.Identity.OriginalTriggerId,s.Identity.GroupId)).Distinct().Count()!=1||
    group.Select(s=>s.Identity.EvaluationId).Distinct(StringComparer.Ordinal).Count()!=4)
    throw new InvalidDataException("FINANCIAL.TAPE.EXACT_FOUR_STRATEGY_SNAPSHOT_GROUP_REQUIRED");
   if(action.OriginalRawOrdinal==ordinal&&action.SourceAvailableNs!=available)throw new InvalidDataException("FINANCIAL.TAPE.SAME_SOURCE_DIFFERENT_TIME");
   prepared.Add(new(action,group));ordinal=action.OriginalRawOrdinal;available=action.SourceAvailableNs;sequence=action.ActionSequence;
  }
  if(seenGroups.Count!=groups.Count)throw new InvalidDataException("FINANCIAL.TAPE.UNSCHEDULED_SNAPSHOT_GROUP");
  return new(subject,prepared.ToImmutable());
 }
}
