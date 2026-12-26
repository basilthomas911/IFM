using System.Text.Json;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier;
public static partial class MatrixVerifier
{
 public static MatrixVerificationReport Verify(MatrixVerificationInput input)
 {
  var errors=new List<string>();void Require(bool yes,string code){if(!yes)errors.Add(code);}
  var c=input.Case;var e=input.Expected;var a=input.Actual;
  Require(e.Schema=="IFM.SP10.SnapshotMatrixExpected.v1"&&e.CaseSha256==input.CaseSha256&&!string.IsNullOrWhiteSpace(e.Scope),"EXPECTED.CASE_PIN_AND_SCOPE");
  Require(c.Profile is EsDailyProfile.SnapshotDecision or EsDailyProfile.StatefulSnapshotSequence,"PROFILE.NONFINANCIAL");
  Require(e.Groups.Length is >0 and <=128&&e.Groups.Select(g=>g.GroupId).Distinct().Count()==e.Groups.Length,"EXPECTED.UNIQUE_BOUNDED_GROUPS");
  Require(c.Snapshots.Length==4*e.Groups.Length&&a.Evaluations.Length==c.Snapshots.Length&&a.Evaluations.Select(v=>v.EvaluationId).Distinct().Count()==a.Evaluations.Length,"ACTUAL.EXACT_EVALUATION_ROSTER");
  Require(a.Evaluations.SelectMany(v=>v.Operators).Select(r=>r.DecisionId).Distinct().Count()==20*e.Groups.Length,"ACTUAL.UNIQUE_DECISION_IDS");
  var deliveryGroups=c.Scenario.OrderBy(s=>long.Parse(s.EventNs.ExactText!,System.Globalization.CultureInfo.InvariantCulture)).ThenBy(s=>s.Priority).ThenBy(s=>long.Parse(s.SourceSequence.ExactText!,System.Globalization.CultureInfo.InvariantCulture)).ThenBy(s=>s.ItemId,StringComparer.Ordinal).Select(s=>s.Input).OfType<EsDailyCanonicalValue.String>().Select(s=>s.Value).Distinct().ToArray();Require(deliveryGroups.SequenceEqual(e.Groups.Select(g=>g.GroupId)),"SCENARIO.EXACT_GROUP_ROSTER");
  VerifyPhysical(input,Require);VerifyDeliveries(c,e,input.Physical,input.Deliveries,Require);var aliases=new Dictionary<string,(string Key,string Receipt,string Disposition)>();var keys=new Dictionary<string,string>();
  foreach(var expected in e.Groups){var rows=VerifyGroupRows(input,expected,Require);var resolutions=rows.Select(r=>r.GroupEvidence).ToArray();Require(resolutions.Length==4&&resolutions.All(r=>r is not null)&&resolutions.Select(r=>r?.ContentHash).Distinct().Count()==1,"GROUP.ONE_COMMON_RESOLUTION");if(resolutions.FirstOrDefault() is{} resolution)VerifyResolution(resolution,expected,aliases,keys,Require);}
  VerifyPrepared(input,Require);if(input.Boundary is{} boundary)MatrixBoundaryVerifier.Verify(input,boundary,Require);
  return new("IFM.SP10.MatrixVerification.v1",errors.Count==0,errors.ToArray(),e.Groups.Length,a.Evaluations.Length,a.Evaluations.Sum(v=>v.Operators.Length),"NotExecuted_NotQualified","Expected tuples are post-run inputs only; no runtime/evaluator invocation");
 }
 public static void VerifySnapshot(EsDailyStrategySnapshot s,PrivateSnapshotEvaluationObservation v,Action<bool,string> require)
 {
  byte[] Canonical(EsDailyStrategySnapshot value)=>EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,EsDailySnapshotJson.CreateOptions())),Limits);
  require(s.SnapshotHash==EsDailySnapshotWire.Hash(s,Limits)&&v.SnapshotHash==s.SnapshotHash&&v.ExpectedSnapshotHash==s.SnapshotHash&&v.Snapshot?.Identity==s.Identity&&v.Snapshot.SnapshotHash==s.SnapshotHash&&v.Snapshot.SnapshotHash==EsDailySnapshotWire.Hash(v.Snapshot,Limits)&&Canonical(s).AsSpan().SequenceEqual(Canonical(v.Snapshot)),"SNAPSHOT.CANONICAL_IDENTITY");
 }
 static List<EsDailyOperatorResult> VerifyGroupRows(MatrixVerificationInput input,ExpectedGroup expected,Action<bool,string> require)
 {
  var snapshots=input.Case.Snapshots.Where(s=>s.Identity.GroupId==expected.GroupId).ToArray();require(snapshots.Length==4&&snapshots.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>()),"GROUP.EXACT_INPUT_ROSTER");
  require(expected.Targets.Length==4&&expected.Targets.Select(t=>t.Target).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>()),"EXPECTED.EXACT_TARGET_ROSTER");var groupRows=new List<EsDailyOperatorResult>();
  foreach(var target in expected.Targets){var ss=snapshots.Where(s=>s.Identity.StrategyCode==target.Target).ToArray();if(ss.Length!=1){require(false,"SNAPSHOT.MISSING_TARGET");continue;}var s=ss[0];var rows=input.Actual.Evaluations.Where(v=>v.EvaluationId==s.Identity.EvaluationId).ToArray();if(rows.Length!=1){require(false,"ACTUAL.MISSING_TARGET");continue;}var v=rows[0];
   VerifySnapshot(s,v,require);VerifyTarget(s,v.Operators,target,require);
   var selection=v.Operators.Where(r=>r.Operator==EsDailyOperator.TradeSelection).ToArray();if(selection.Length==1)groupRows.Add(selection[0]);else require(false,"GROUP.EXACT_SELECTION");
   require(v.SnapshotProjected&&v.OperatorsProjected==5&&v.FinalizationProjected&&v.Finalization is not null,"READMODEL.FIVE_TERMINAL");
   if(v.Finalization is{} f){require(f.Identity==s.Identity&&f.SnapshotHash==s.SnapshotHash&&f.FinancialReceipts.IsEmpty&&f.TerminalResults.Length==5,"FINALIZATION.IDENTITY_AND_NO_FINANCIAL");for(var i=0;i<Math.Min(5,v.Operators.Length);i++)require(i<f.TerminalResults.Length&&f.TerminalResults[i].Operator==v.Operators[i].Operator&&f.TerminalResults[i].DecisionId==v.Operators[i].DecisionId&&f.TerminalResults[i].ContentSha256==Hash(v.Operators[i]),"FINALIZATION.ACTUAL_CANONICAL_CHAIN");}
  }return groupRows;
 }
}
