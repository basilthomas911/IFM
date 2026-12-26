using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
public partial class PressureOutcomeTests
{
 static EsDailyStrategySnapshot Seal(EsDailyStrategySnapshot s)=>s with{SnapshotHash=EsDailySnapshotWire.Hash(s with{SnapshotHash=null},Limits)};
 [Fact]public async Task CertifiedNoWaveStillRecordsAllTwentyActualDecisions(){var snapshots=Original().Select(s=>Seal(SetWave(s,Certified(s)))).ToArray();using var evaluator=new HistoricalSnapshotWorkflowEvaluator(Limits,TimeProvider.System,TimeSpan.FromSeconds(2),16,100);var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","SyntheticControlled.UnitTest",ExactText:"1");var clock=new EsDailyClockMapping("SyntheticIdentity","1","UTC","UTC","UTC",n,n,n,n);var actual=await evaluator.EvaluateGroupAsync(snapshots.Select(s=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),s,s.PriorContext.Value??new(),clock,"NoWaveActualWorkflow")).ToArray());Assert.Equal(20,actual.Decisions.Length);Assert.All(actual.Decisions,d=>Assert.Equal(EsDailyExecutionStatus.Evaluated,d.ExecutionStatus));Assert.Equal(2,actual.Decisions.Count(d=>d.ReasonCode=="RD.WAVE_NOT_YET_OBSERVED"));Assert.DoesNotContain(actual.Decisions,d=>d.BusinessDecision is EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable or EsDailyBusinessDecision.RiskApproved);Assert.False(actual.FinancialActionsPerformed);}
 [Fact]public async Task ActualPressureOutcomeSurvivesCandidateAssessmentAndGroupEvidence(){
  var all=Snapshots().Select(Seal).ToArray();using var coordinator=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>DateTimeOffset.UtcNow.AddSeconds(2),Limits,16,100);
  ImmutableArray<EsDailyOperatorResult> Prior(EsDailyStrategySnapshot s,bool eligible){
   EsDailyOperatorResult Stage(EsDailyOperator op,EsDailyBusinessDecision decision)=>new(){DecisionId=Guid.NewGuid().ToString(),Identity=s.Identity,SnapshotHash=s.SnapshotHash!,Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=decision,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="SyntheticControlled.CoordinatorContract",ReasonCode="SyntheticControlled.Upstream",Explanation="Synthetic upstream eligibility for evidence transport component test"};
   var first=Stage(EsDailyOperator.RegimeDiscovery,eligible?EsDailyBusinessDecision.Eligible:EsDailyBusinessDecision.NotApplicable);var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(first,EsDailySnapshotJson.CreateOptions())),Limits);var second=Stage(EsDailyOperator.MarketCondition,eligible?EsDailyBusinessDecision.Eligible:EsDailyBusinessDecision.BlockedByUpstream) with{PreviousResults=[new(first.DecisionId,hash,first.Operator)]};return[first,second];
  }
  var results=await Task.WhenAll(all.Select((s,i)=>coordinator.ResolveAsync(s,i==0?EsDailySnapshotEconomicRules.Assess(s):null,Prior(s,i==0),default).AsTask()));var own=results[0];Assert.Equal(EsDailyBusinessDecision.Selected,own.BusinessDecision);Assert.Single(own.CandidateAssessment!.Checks,c=>c.RuleCode=="TS.PRESSURE_OUTCOME");Assert.All(results,r=>Assert.Single(r.GroupEvidence!.Assessments.Single(a=>a.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).Checks,c=>c.RuleCode=="TS.PRESSURE_OUTCOME"));
 }
}
