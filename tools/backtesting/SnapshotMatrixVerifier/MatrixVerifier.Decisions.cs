using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier;
public static partial class MatrixVerifier
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static string Hash(EsDailyOperatorResult r)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits);
 public static void VerifyTarget(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult[] actual,ExpectedTarget expected,Action<bool,string> require)
 {
  var stages=Enum.GetValues<EsDailyOperator>();require(expected.Operators.Length==5&&expected.Operators.Select(r=>r.Operator).SequenceEqual(stages)&&expected.Operators.All(r=>r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&Enum.IsDefined(r.Decision)&&!string.IsNullOrWhiteSpace(r.ReasonCode)),"EXPECTED.FIVE_ORDERED_OPERATORS");require(actual.Length==5,"ACTUAL.FIVE_OPERATORS");
  for(var i=0;i<Math.Min(5,Math.Min(actual.Length,expected.Operators.Length));i++){var a=actual[i];var e=expected.Operators[i];require(a.Operator==e.Operator&&a.Identity==snapshot.Identity&&a.SnapshotHash==snapshot.SnapshotHash&&a.ExecutionStatus==e.ExecutionStatus&&a.BusinessDecision==e.Decision&&a.ReasonCode==e.ReasonCode&&!string.IsNullOrWhiteSpace(a.Explanation),"TUPLE."+snapshot.Identity.StrategyCode+"."+e.Operator);require(a.PreviousResults.Length==i,"PRIOR.EXACT_ROSTER");for(var p=0;p<Math.Min(i,a.PreviousResults.Length);p++)require(a.PreviousResults[p].Operator==stages[p]&&a.PreviousResults[p].DecisionId==actual[p].DecisionId&&a.PreviousResults[p].ContentSha256==Hash(actual[p]),"PRIOR.CANONICAL_REFERENCE");}
 }
 public static void VerifyResolution(EsDailySelectionGroupEvidence g,ExpectedGroup expected,Dictionary<string,(string Key,string Receipt,string Disposition)> aliases,Dictionary<string,string> keys,Action<bool,string> require)
 {
  var e=expected.Resolution;require(g.GroupId==expected.GroupId&&g.PolicyId=="RejectSimultaneous.v1"&&g.Roster.SequenceEqual(Enum.GetValues<EsDailyStrategyCode>())&&g.Assessments.Length==4&&g.Assessments.Select(a=>a.Identity.StrategyCode).Distinct().Count()==4,"GROUP.IDENTITY_AND_ROSTER");
  require(g.OutcomeCode==e.OutcomeCode&&g.Eligible.SequenceEqual(e.Eligible)&&g.Unknown.SequenceEqual(e.Unknown)&&g.FinalSelected.SequenceEqual(e.FinalSelected),"GROUP.EXACT_OUTCOME");
  var node=JsonSerializer.SerializeToNode(g,EsDailySnapshotJson.CreateOptions())!.AsObject();node.Remove("contentHash");require(g.ContentHash==EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(node)),Limits),"GROUP.CANONICAL_HASH");require(g.ConsumptionOutcomes.Length==e.Consumption.Length,"CONSUMPTION.EXACT_COUNT");
  foreach(var wanted in e.Consumption){var rows=g.ConsumptionOutcomes.Where(o=>o.StrategyCode==wanted.Target).ToArray();if(rows.Length!=1){require(false,"CONSUMPTION.EXACT_TARGET");continue;}var actual=rows[0];require(actual.Disposition==wanted.Disposition&&actual.Receipt.Status==EsDailyFieldStatus.Present&&!string.IsNullOrWhiteSpace(actual.OpportunityKey),"CONSUMPTION.EXACT_DISPOSITION");var receipt=actual.Receipt.Value?.EventId.Value??"";require(!string.IsNullOrWhiteSpace(receipt),"CONSUMPTION.ACTUAL_RECEIPT");
   if(aliases.TryGetValue(wanted.OpportunityAlias,out var prior)){require(actual.OpportunityKey==prior.Key&&receipt==prior.Receipt,"CONSUMPTION.SAME_ORIGINAL_KEY_RECEIPT");require(actual.Disposition=="Already"+prior.Disposition,"CONSUMPTION.NO_REOPEN");}else{require(actual.Disposition is "Consumed" or "Closed","CONSUMPTION.INITIAL_ONE_SHOT");require(!keys.TryGetValue(actual.OpportunityKey,out var oldAlias)||oldAlias==wanted.OpportunityAlias,"CONSUMPTION.DISTINCT_ALIAS");keys[actual.OpportunityKey]=wanted.OpportunityAlias;aliases[wanted.OpportunityAlias]=(actual.OpportunityKey,receipt,actual.Disposition);}
  }
 }
}
