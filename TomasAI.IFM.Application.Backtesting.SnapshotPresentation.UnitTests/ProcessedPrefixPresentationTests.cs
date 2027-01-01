using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests;

public sealed class ProcessedPrefixPresentationTests
{
 static string Hash(EsDailyOperatorResult result)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,PresentationFixture.Json)),new(128,1048576,100000));
 static PresentationFixture Fixture()
 {
  // Self-contained explicit supplied data, independent of absent external historical test files.
  var snapshots=EsDailySnapshotCapture.Capture(new("prefix-presentation","scope",Guid.NewGuid(),EventNs:1793716200000000000,KnowledgeCutNs:1793716200000000000,SignalCreatedNs:1793716200000000000,OriginalCreatedOnNs:1793716200000000000,ClockDomain:"UTC",InstrumentFacts:EsDailyField<EsDailyInstrumentSession>.Present(new(){Contract=EsDailyField<string>.Present("ES20261218"),ValueDate=EsDailyField<string>.Present("2026-11-03")})),null,new(128,1048576,100000));
  return new(snapshots.Select(s=>
  {
   var actual=new List<EsDailyOperatorResult>();for(var i=1;i<=3;i++)actual.Add(new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId=Guid.NewGuid().ToString("D"),Operator=(EsDailyOperator)i,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=i==3?EsDailyBusinessDecision.NotEligible:EsDailyBusinessDecision.Eligible,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="PresentationFixture.NotStrategyQualification",ReasonCode="UNIT.SUPPLIED",Explanation="Supplied processed operator decision",PreviousResults=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray()});
   var final=new EsDailyStrategyEvaluationFinalized(new("EsDailyStrategyEvaluationFinalized",Major:2),Guid.NewGuid().ToString("D"),s.Identity,s.SnapshotHash!,actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray(),new("Applicable","NoTrade","Ready","Complete","Unknown","NotObserved","Supplied terminal No Trade",true,[]),[],null);
   return(s,actual.ToArray(),final);
  }));
 }
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)]
 public async Task Finalized_short_prefix_has_every_actual_decision_and_explicit_not_run_slots(int count)
 {
  var f=Fixture();var index=f.Records.FindIndex(r=>r.Snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);var original=f.Records[index];var actual=original.Results.Take(count).ToArray();
  actual[^1]=actual[^1] with{BusinessDecision=EsDailyBusinessDecision.NotEligible,ReasonCode="UNIT.PROCESSED_TERMINAL",Explanation="A supplied terminal No Trade decision",GroupEvidence=null,CandidateAssessment=null};
  foreach(var r in actual)f.ResultHashes[r.DecisionId]=Hash(r);
  var refs=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray();
  f.Records[index]=(original.Snapshot,actual,original.Final with{Schema=new("EsDailyStrategyEvaluationFinalized",Major:2),TerminalResults=refs,Aggregate=original.Final.Aggregate with{StrategyState="NoTrade"}});
  var detail=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(EsDailyPresentationKind.Evaluation),default);var row=JsonSerializer.Deserialize<EsDailyPresentationPage>(detail.BodyUtf8,PresentationFixture.Json)!.Evaluations.Single();
  Assert.Equal(count,row.Operators.Count(r=>r.ProjectionState=="Observed"));Assert.Equal(5-count,row.Operators.Count(r=>r.ProjectionState=="NotRun"));Assert.Equal(actual.Select(r=>r.DecisionId),row.Operators.Take(count).Select(r=>r.DecisionId));
  Assert.Equal("NotEligible",row.Operators[count-1].BusinessDecision);Assert.False(row.RiskApproved);Assert.True(row.Recording.ProcessedDecisionPrefixComplete);Assert.Equal(count,row.Recording.ProcessedOperatorCount);Assert.False(row.Recording.FiveOperatorRowsObserved);
  var grid=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(),default);var projected=JsonSerializer.Deserialize<EsDailyPresentationPage>(grid.BodyUtf8,PresentationFixture.Json)!.Evaluations.Single(r=>r.EvaluationId==row.EvaluationId);
  Assert.Equal(count,projected.Operators.Count(r=>r.ProjectionState=="Observed"));Assert.Equal(5-count,projected.Operators.Count(r=>r.ProjectionState=="NotRun"));Assert.True(projected.Recording.ProcessedDecisionPrefixComplete);
 }
 [Fact]public async Task Actual_after_failure_preserves_positive_stage_and_exposes_workflow_error_in_grid_and_detail()
 {
  var f=Fixture();var index=f.Records.FindIndex(r=>r.Snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);var original=f.Records[index];var actual=original.Results.Take(1).ToArray();var failure=new EsDailyWorkflowFailure(actual[0].Operator,"After","InjectedObserverFailure","An actual supplied boundary error");
  f.Records[index]=(original.Snapshot,actual,original.Final with{TerminalResults=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray(),WorkflowFailure=failure,Aggregate=original.Final.Aggregate with{StrategyState="StrategyError"}});
  foreach(var kind in new[]{EsDailyPresentationKind.Session,EsDailyPresentationKind.Evaluation})
  {
   var response=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(kind),default);var row=JsonSerializer.Deserialize<EsDailyPresentationPage>(response.BodyUtf8,PresentationFixture.Json)!.Evaluations.Single(r=>r.EvaluationId==original.Snapshot.Identity.EvaluationId);
   Assert.Equal("Eligible",row.Operators[0].BusinessDecision);Assert.Equal("Evaluated",row.Operators[0].ExecutionStatus);Assert.Equal("StrategyError",row.Recording.WorkflowTerminalOutcome);Assert.Equal(failure,row.Recording.WorkflowFailure);Assert.True(row.Recording.ProcessedDecisionPrefixComplete);Assert.Equal(4,row.Operators.Count(r=>r.ProjectionState=="NotRun"));
  }
 }
 [Fact]public async Task Grid_and_detail_preserve_full_saved_explanation_including_spacing_and_more_than_four_kibibytes()
 {
  var f=Fixture();var index=f.Records.FindIndex(r=>r.Snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);var original=f.Records[index];var actual=new List<EsDailyOperatorResult>();
  foreach(var result in original.Results){var updated=result with{Explanation="Observed  2.50; required 3.00.\n"+new string('x',9000),PreviousResults=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray()};actual.Add(updated);f.ResultHashes[updated.DecisionId]=Hash(updated);}
  f.Records[index]=(original.Snapshot,actual.ToArray(),original.Final with{TerminalResults=actual.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray()});
  foreach(var kind in new[]{EsDailyPresentationKind.Session,EsDailyPresentationKind.Evaluation}){var response=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(kind),default);var row=JsonSerializer.Deserialize<EsDailyPresentationPage>(response.BodyUtf8,PresentationFixture.Json)!.Evaluations.Single(r=>r.EvaluationId==original.Snapshot.Identity.EvaluationId);Assert.Equal(actual.Select(r=>r.Explanation),row.Operators.Take(3).Select(r=>r.Explanation));}
  Assert.All(f.Transaction.Calls.Where(c=>c.Sql.StartsWith("WITH parent",StringComparison.Ordinal)),c=>Assert.DoesNotContain("Grid preview",c.Sql));
 }
}
