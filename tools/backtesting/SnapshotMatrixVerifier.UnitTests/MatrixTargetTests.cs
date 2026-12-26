using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotMatrixVerifier;
using Ifm.SnapshotOpeningVerifier.UnitTests;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier.UnitTests;
public sealed class MatrixTargetTests
{
 static (EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult[] Rows,ExpectedTarget Expected) Input(EsDailyStrategyCode target,string state)
 {
  var s=OpeningVerifierTests.Snapshot(target);
  // Authored terminal contracts: waiting/later are economic no-candidates; missing ATR belongs to Market.
  ExpectedOperator[] expected=state=="unavailable"?[new(EsDailyOperator.RegimeDiscovery,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.Eligible,"RD.ELIGIBLE"),new(EsDailyOperator.MarketCondition,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.InputUnavailable,"MC.INPUT_UNAVAILABLE"),new(EsDailyOperator.TradeSelection,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.BlockedByUpstream,"TS.BLOCKED_BY_UPSTREAM"),new(EsDailyOperator.OrderComposition,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.UPSTREAM_BLOCKED"),new(EsDailyOperator.RiskManagement,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.UPSTREAM_BLOCKED")]:[new(EsDailyOperator.RegimeDiscovery,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.Eligible,"RD.ELIGIBLE"),new(EsDailyOperator.MarketCondition,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.Eligible,"MC.AVAILABLE"),new(EsDailyOperator.TradeSelection,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.NotEligible,state=="waiting"?"TS.WAITING_FIRST_EVENT":"TS.MISSED_FIRST_EVENT"),new(EsDailyOperator.OrderComposition,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.UPSTREAM_BLOCKED"),new(EsDailyOperator.RiskManagement,EsDailyExecutionStatus.Evaluated,EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.UPSTREAM_BLOCKED")];
  var rows=new List<EsDailyOperatorResult>();foreach(var e in expected){var refs=rows.Select(r=>new EsDailyResultReference(r.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),new(128,1048576,100000)),r.Operator)).ToImmutableArray();rows.Add(new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId="controlled-"+e.Operator,Operator=e.Operator,ExecutionStatus=e.ExecutionStatus,BusinessDecision=e.Decision,ReasonCode=e.ReasonCode,Explanation="Controlled verifier evidence only; no strategy execution",EvaluatorVersion="ControlledFixture.v1",PreviousResults=refs});}
  return(s,rows.ToArray(),new(target,expected));
 }
 public static IEnumerable<object[]> Cases()=>Enum.GetValues<EsDailyStrategyCode>().SelectMany(t=>new[]{"waiting","later","unavailable"}.Select(state=>new object[]{t,state}));
 [Theory][MemberData(nameof(Cases))] public void AuthoredHealthyNoTradeOrUnavailableRetainsOwningStage(EsDailyStrategyCode target,string state){var v=Input(target,state);var errors=new List<string>();MatrixVerifier.VerifyTarget(v.Snapshot,v.Rows,v.Expected,(yes,code)=>{if(!yes)errors.Add(code);});Assert.Empty(errors);}
 [Theory][MemberData(nameof(Cases))] public void GreenOrGenericReplacementCannotHideDeclaredStop(EsDailyStrategyCode target,string state)
 {
  var v=Input(target,state);var index=state=="unavailable"?1:2;v.Rows[index]=v.Rows[index] with{BusinessDecision=EsDailyBusinessDecision.Eligible,ReasonCode="GENERIC.GREEN"};var errors=new List<string>();MatrixVerifier.VerifyTarget(v.Snapshot,v.Rows,v.Expected,(yes,code)=>{if(!yes)errors.Add(code);});Assert.Contains(errors,c=>c.StartsWith("TUPLE."));
 }
 [Fact] public void TechnicalFailureCannotBecomeHealthyByChangingExpectedTuple(){var v=Input(EsDailyStrategyCode.MorningBull,"waiting");v.Rows[0]=v.Rows[0] with{ExecutionStatus=EsDailyExecutionStatus.Failed};v.Expected.Operators[0]=v.Expected.Operators[0] with{ExecutionStatus=EsDailyExecutionStatus.Failed};var errors=new List<string>();MatrixVerifier.VerifyTarget(v.Snapshot,v.Rows,v.Expected,(yes,code)=>{if(!yes)errors.Add(code);});Assert.Contains("EXPECTED.FIVE_ORDERED_OPERATORS",errors);}
}
