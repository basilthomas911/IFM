using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class OpeningVerifierTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 internal static EsDailyStrategySnapshot Snapshot(EsDailyStrategyCode strategy)=>new(){Identity=new(new("EsDailyIdentity"),"ControlledVerifierFixture","opening",Guid.Parse("443fd628-b19b-42ae-b81b-6bff5d9009a0"),"opaque-evaluation-"+strategy,"snapshot-"+strategy,"group",strategy,"Daily","VerifierFixture.v1"),SnapshotHash=new string('a',64)};
 // Independent spec tuples: Up wave at14:33; morning windows active, afternoon windows inactive.
 // Records are verifier inputs only, never injected into a workflow.
 internal static EsDailyOperatorResult[] Expected(EsDailyStrategySnapshot s)
 {
  var positive=s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull;
  EsDailyBusinessDecision[] decisions=positive?[EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Selected,EsDailyBusinessDecision.Composed,EsDailyBusinessDecision.RiskApproved]:[s.Identity.StrategyCode==EsDailyStrategyCode.MorningBear?EsDailyBusinessDecision.NotEligible:EsDailyBusinessDecision.NotApplicable,EsDailyBusinessDecision.BlockedByUpstream,EsDailyBusinessDecision.BlockedByUpstream,EsDailyBusinessDecision.BlockedByUpstream,EsDailyBusinessDecision.BlockedByUpstream];
  string[] reasons=positive?["RD.ELIGIBLE","MC.AVAILABLE","ES_DAILY.SOLE_CANDIDATE","OC.COMPOSED","RM.PURE_RISK_APPROVED"]:[s.Identity.StrategyCode==EsDailyStrategyCode.MorningBear?"RD.WAVE_DIRECTION":"RD.OUTSIDE_ENTRY_WINDOW","PIPELINE.UPSTREAM_BLOCKED","TS.BLOCKED_BY_UPSTREAM","PIPELINE.UPSTREAM_BLOCKED","PIPELINE.UPSTREAM_BLOCKED"];
  var result=new List<EsDailyOperatorResult>();for(var i=0;i<5;i++){result.Add(new(){DecisionId="decision-"+i,Identity=s.Identity,SnapshotHash=s.SnapshotHash!,Operator=(EsDailyOperator)(i+1),ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=decisions[i],EvaluatorVersion="VerifierInputOnly",ReasonCode=reasons[i],Explanation="Independent controlled verifier fixture, no strategy execution",PreviousResults=result.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray()});}return result.ToArray();
 }
 static string Hash(EsDailyOperatorResult r)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits);
 static List<string> Check(EsDailyStrategySnapshot s,EsDailyOperatorResult[] rows){var failures=new List<string>();OpeningVerifier.VerifyResults(s,rows,(yes,code)=>{if(!yes)failures.Add(code);});return failures;}
 [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void IndependentExactTwentyStageTupleMatrixAccepted(EsDailyStrategyCode strategy){var s=Snapshot(strategy);Assert.Empty(Check(s,Expected(s)));}
 [Fact] public void MorningBearCannotBeMisreportedAsOutsideWindow(){var s=Snapshot(EsDailyStrategyCode.MorningBear);var r=Expected(s);r[0]=r[0] with{BusinessDecision=EsDailyBusinessDecision.NotApplicable,ReasonCode="RD.OUTSIDE_ENTRY_WINDOW"};Assert.Contains(Check(s,r),f=>f.StartsWith("RESULT.EXACT_TUPLE"));}
 [Theory][InlineData("duplicatePrior")][InlineData("foreignPrior")][InlineData("wrongHash")][InlineData("omittedPrior")][InlineData("reorderedPrior")]
 public void CanonicalPriorChainCannotBeSpoofed(string mutation)
 {
  var s=Snapshot(EsDailyStrategyCode.MorningBull);var r=Expected(s);var p=r[4].PreviousResults;
  p=mutation switch{"duplicatePrior"=>[p[0],p[0],p[2],p[3]],"foreignPrior"=>[p[0] with{DecisionId="foreign"},p[1],p[2],p[3]],"wrongHash"=>[p[0] with{ContentSha256=new string('f',64)},p[1],p[2],p[3]],"omittedPrior"=>[p[0],p[1],p[2]],_=>[p[1],p[0],p[2],p[3]]};r[4]=r[4] with{PreviousResults=p};Assert.Contains(Check(s,r),f=>f.StartsWith("RESULT.PRIOR"));
 }
 [Theory][InlineData("falseGreen")][InlineData("technical")][InlineData("emptyExplanation")][InlineData("foreignSnapshot")][InlineData("wrongOrder")][InlineData("missingStage")]
 public void MisleadingOrIncompleteOperatorEvidenceRejects(string mutation)
 {
  var s=Snapshot(EsDailyStrategyCode.AfternoonBullFade);var r=Expected(s);if(mutation=="missingStage")r=r[..4];else r[0]=mutation switch{"falseGreen"=>r[0] with{BusinessDecision=EsDailyBusinessDecision.Eligible},"technical"=>r[0] with{ExecutionStatus=EsDailyExecutionStatus.Failed},"emptyExplanation"=>r[0] with{Explanation=""},"foreignSnapshot"=>r[0] with{SnapshotHash="other"},_=>r[0] with{Operator=EsDailyOperator.MarketCondition}};Assert.NotEmpty(Check(s,r));
 }
}
