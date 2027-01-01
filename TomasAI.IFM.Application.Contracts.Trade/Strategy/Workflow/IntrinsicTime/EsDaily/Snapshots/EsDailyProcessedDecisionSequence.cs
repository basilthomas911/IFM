using System.Collections.Immutable;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

/// <summary>Structural contract for the actual ordered operator prefix. Does not execute strategy rules.</summary>
public static class EsDailyProcessedDecisionSequence
{
 public const int Version=2;
 public static bool Positive(EsDailyOperator stage,EsDailyExecutionStatus execution,EsDailyBusinessDecision? decision)=>execution==EsDailyExecutionStatus.Evaluated&&decision==(stage switch
 {EsDailyOperator.RegimeDiscovery or EsDailyOperator.MarketCondition=>EsDailyBusinessDecision.Eligible,EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.RiskApproved});
 public static bool Continues(EsDailyOperator stage,EsDailyExecutionStatus execution,EsDailyBusinessDecision? decision)=>stage!=EsDailyOperator.RiskManagement&&Positive(stage,execution,decision);
 public static bool SupportsFinalization(EsDailySchema schema)=>schema.Name=="EsDailyStrategyEvaluationFinalized"&&schema.Major is 1 or 2&&schema.Minor==0&&schema.EncodingVersion==EsDailyCanonical.Version;
 public static bool OrderedReferences(ImmutableArray<EsDailyResultReference> references,bool legacyFiveSlots=false)
 {
  if(references.IsDefaultOrEmpty||references.Length>5||legacyFiveSlots&&references.Length!=5)return false;
  for(var i=0;i<references.Length;i++)if(references[i].Operator!=(EsDailyOperator)(i+1)||string.IsNullOrEmpty(references[i].DecisionId)||references[i].ContentSha256 is not{Length:64})return false;
  return references.Select(r=>r.DecisionId).Distinct(StringComparer.Ordinal).Count()==references.Length;
 }
 public static bool Valid(IReadOnlyList<EsDailyOperatorResult> results,bool finalized=true,bool legacyFiveSlots=false,EsDailyWorkflowFailure? workflowFailure=null)
 {
  if(results.Count is<1 or>5||legacyFiveSlots&&results.Count!=5)return false;
  for(var i=0;i<results.Count;i++)
  {
   var r=results[i];if(r.Operator!=(EsDailyOperator)(i+1)||r.ExecutionStatus is EsDailyExecutionStatus.Pending or EsDailyExecutionStatus.Running)return false;
   if(!legacyFiveSlots&&r.BusinessDecision==EsDailyBusinessDecision.BlockedByUpstream)return false;
   if(!legacyFiveSlots&&i<results.Count-1&&!Continues(r.Operator,r.ExecutionStatus,r.BusinessDecision))return false;
   if(r.PreviousResults.Length!=i)return false;
   for(var p=0;p<i;p++)if(r.PreviousResults[p].Operator!=(EsDailyOperator)(p+1)||r.PreviousResults[p].DecisionId!=results[p].DecisionId)return false;
  }
  var last=results[^1];if(workflowFailure is not null&&(legacyFiveSlots||!ValidFailure(workflowFailure,last)))return false;
  return legacyFiveSlots||!finalized||workflowFailure is not null||!Continues(last.Operator,last.ExecutionStatus,last.BusinessDecision);
 }
 public static bool ValidFailure(EsDailyWorkflowFailure failure,EsDailyOperatorResult actualLast)=>failure.Operator==actualLast.Operator&&failure.Boundary is "Before" or "After"&&failure.Category is{Length:>0 and<=128}&&failure.Explanation is{Length:<=512}&&(failure.Boundary!="Before"||actualLast.ExecutionStatus!=EsDailyExecutionStatus.Evaluated);
}
