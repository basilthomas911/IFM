using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.InMemoryCSharp;
/// <summary>Fault-test oracle only. Normal selection keeps its own proof-based reasons after an observer fence.</summary>
public static class CampaignAfterOperatorExpectation
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1024*1024,100000);
 public static bool Matches(EsDailyOperator stage,EsDailyOperatorResult original,ImmutableArray<EsDailyOperatorResult> actual,ImmutableArray<EsDailySnapshotObserverFailure> failures,int handoffCalls)
 {
  var positive=stage switch{EsDailyOperator.RegimeDiscovery or EsDailyOperator.MarketCondition=>EsDailyBusinessDecision.Eligible,EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.RiskApproved};
  if(original.Operator!=stage||original.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||original.BusinessDecision!=positive||handoffCalls!=0||failures.Length!=1||
   failures.Count(f=>f.Identity==original.Identity&&f.Operator==stage&&f.Boundary=="After"&&f.Category==nameof(InjectedHarnessException))!=1)return false;
  var rows=actual.Where(r=>r.Identity==original.Identity).OrderBy(r=>r.Operator).ToArray();
  if(rows.Length!=5||rows.Select(r=>r.Operator).Distinct().Count()!=5||rows.Any(r=>r.SnapshotHash!=original.SnapshotHash))return false;
  foreach(var row in rows.Where(r=>r.Operator>stage))
  {
   if(!row.PreviousResults.SequenceEqual(rows.Where(p=>p.Operator<row.Operator).Select(Reference)))return false;
   if(row.Operator==EsDailyOperator.TradeSelection&&stage<EsDailyOperator.TradeSelection){if(!SelectionUnknown(stage,original,rows,row))return false;}
   else if(row.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||row.BusinessDecision!=EsDailyBusinessDecision.BlockedByUpstream||row.ReasonCode!="PIPELINE.OBSERVER_FAILURE")return false;
  }
  return true;
 }
 static bool SelectionUnknown(EsDailyOperator failedAfter,EsDailyOperatorResult original,EsDailyOperatorResult[] rows,EsDailyOperatorResult selection)
 {
  var expectedDecision=failedAfter==EsDailyOperator.RegimeDiscovery?EsDailyBusinessDecision.BlockedByUpstream:EsDailyBusinessDecision.InputUnavailable;
  var expectedReason=failedAfter==EsDailyOperator.RegimeDiscovery?"TS.BLOCKED_BY_UPSTREAM":"ES_DAILY.SELECTION_GROUP_UNAVAILABLE";
  var candidate=selection.CandidateAssessment;var group=selection.GroupEvidence;
  if(selection.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||selection.BusinessDecision!=expectedDecision||selection.ReasonCode!=expectedReason||candidate is null||group is null)return false;
  if(candidate.Identity!=original.Identity||candidate.SnapshotHash!=original.SnapshotHash||candidate.Participation!=EsDailyParticipation.PotentialContenderUnknown||candidate.ReasonCode!="TS.UPSTREAM_UNAVAILABLE"||
   candidate.ContentHash!=ContentHash(candidate)||!candidate.UpstreamResults.SequenceEqual(rows.Where(r=>r.Operator<EsDailyOperator.TradeSelection).Select(Reference)))return false;
  if(group.GroupId!=original.Identity.GroupId||group.Namespace!=original.Identity.Namespace||group.EvaluationScopeId!=original.Identity.EvaluationScopeId||group.OriginalTriggerId!=original.Identity.OriginalTriggerId||
   group.ContentHash!=ContentHash(group)||group.OutcomeCode!="ES_DAILY.SELECTION_GROUP_UNAVAILABLE"||!group.Unknown.SequenceEqual([EsDailyStrategyCode.MorningBull])||!group.Eligible.IsEmpty||group.ProposedWinner is not null||!group.FinalSelected.IsEmpty||!group.ConsumptionOutcomes.IsEmpty)return false;
  var roster=Enum.GetValues<EsDailyStrategyCode>();var own=group.Assessments.Where(a=>a.Identity==original.Identity).ToArray();
  if(!group.Roster.Order().SequenceEqual(roster.Order())||group.Assessments.Length!=4||group.Assessments.Select(a=>a.Identity.StrategyCode).Distinct().Count()!=4||own.Length!=1||own[0].ContentHash!=candidate.ContentHash||ContentHash(own[0])!=candidate.ContentHash||own[0].Participation!=EsDailyParticipation.PotentialContenderUnknown)return false;
  if(failedAfter==EsDailyOperator.RegimeDiscovery&&!candidate.Checks.Any(c=>c.RuleCode=="PIPELINE.OBSERVER_FAILURE"))return false;
  return true;
 }
 static EsDailyResultReference Reference(EsDailyOperatorResult result)=>new(result.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,EsDailySnapshotJson.CreateOptions())),Limits),result.Operator);
 static string ContentHash<T>(T value){var node=(EsDailyCanonicalValue.Map)EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,EsDailySnapshotJson.CreateOptions()));return EsDailyCanonical.Hash(node with{Entries=node.Entries.Where(e=>e.Key!="contentHash").ToImmutableArray()},Limits);}
}
