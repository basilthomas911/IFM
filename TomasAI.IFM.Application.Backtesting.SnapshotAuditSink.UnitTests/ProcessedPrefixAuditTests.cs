using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

// Supplied recorder facts only; these fixtures never claim business or financial qualification.
internal static class AuditProcessedDecisionFixture
{
 internal static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 internal static EsDailyOperatorResult[] Results(EsDailyStrategySnapshot s,int terminal=5,bool error=false)
 {
  var results=new List<EsDailyOperatorResult>();
  for(var i=1;i<=terminal;i++)
  {
   var stage=(EsDailyOperator)i;var positive=i==5?EsDailyBusinessDecision.RiskApproved:i==4?EsDailyBusinessDecision.Composed:i==3?EsDailyBusinessDecision.Selected:EsDailyBusinessDecision.Eligible;
   var refs=results.Select(r=>new EsDailyResultReference(r.DecisionId,Hash(r),r.Operator)).ToImmutableArray();
   var r=new EsDailyOperatorResult{Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId=Guid.NewGuid().ToString("D"),Operator=stage,ExecutionStatus=error&&i==terminal?EsDailyExecutionStatus.Failed:EsDailyExecutionStatus.Evaluated,
    BusinessDecision=error&&i==terminal?EsDailyBusinessDecision.NoDecision:i==terminal&&terminal<5?EsDailyBusinessDecision.NotEligible:positive,RecordingIdentity=EsDailyRecordingIdentity.Actor,
    EvaluatorVersion="RecorderFixture.NotStrategyQualification",ReasonCode="AUDIT.FIXTURE",Explanation="A supplied actual recorder decision.",PreviousResults=refs};
   if(r.BusinessDecision==EsDailyBusinessDecision.Selected)r=r with{GroupEvidence=new(){GroupId=s.Identity.GroupId,ContentHash=new('a',64),Namespace=s.Identity.Namespace,EvaluationScopeId=s.Identity.EvaluationScopeId,OutcomeCode="RecorderFixture"},CandidateAssessment=new(new("SelectionCandidateAssessment"),"recorder-assessment",new('b',64),s.Identity,s.SnapshotHash!,EsDailyParticipation.EligibleCandidate,"AUDIT.FIXTURE","Recorder fixture",[],refs,new(),new())};
   results.Add(r);
  }
  return results.ToArray();
 }
 internal static string Hash(EsDailyOperatorResult r)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits);
}
public sealed class ProcessedPrefixAuditTests
{
 static EsDailyAuditSinkOptions Options=>new(32,128L*1048576,32,16L*1048576,64,TimeSpan.FromSeconds(3),TimeSpan.FromMilliseconds(200),TimeSpan.FromSeconds(5));
 static EsDailyStrategySnapshot Snapshot()=>EsDailySnapshotCapture.Capture(new("processed-prefix","scope",Guid.NewGuid()),null,AuditProcessedDecisionFixture.Limits)[0];
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)]
 public async Task Actual_after_boundary_failure_preserves_positive_operator_and_finalizes_one_workflow_error(int count)
 {
  var events=new ConcurrentQueue<EsDailyAuditEvent>();await using var sink=new EsDailyBoundedAuditSink((e,_)=>{events.Enqueue(e);return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true));},Options,AuditProcessedDecisionFixture.Limits);await sink.StartAsync();var s=Snapshot();var actual=AuditProcessedDecisionFixture.Results(s,5).Take(count).ToImmutableArray();
  await sink.BeginWorkflowAsync(s,default);foreach(var r in actual)await sink.RecordAsync(s,r,default);await sink.DrainAsync();Assert.Empty(events.OfType<EsDailyStrategyEvaluationFinalizedEvent>());
  await sink.RecordWorkflowFailureAsync(s,actual,new(s.Identity,actual[^1].Operator,"After","InjectedObserverFailure","Supplied actual observer failure"),default);await sink.DrainAsync();
  Assert.Equal(0,sink.Status.Dropped);Assert.Equal(count+2,events.Count);Assert.Equal(1,sink.Status.Finalized);
  using var doc=events.OfType<EsDailyStrategyEvaluationFinalizedEvent>().Single().ReadPayload(AuditProcessedDecisionFixture.Limits);var final=doc.RootElement.Deserialize<EsDailyStrategyEvaluationFinalized>(EsDailySnapshotJson.CreateOptions())!;
  Assert.Equal("StrategyError",final.Aggregate.StrategyState);Assert.Equal(count,final.TerminalResults.Length);Assert.Equal(actual[^1].Operator,final.WorkflowFailure!.Operator);Assert.True(EsDailyProcessedDecisionSequence.Valid(actual,workflowFailure:final.WorkflowFailure));
  Assert.All(actual,r=>Assert.Equal(EsDailyExecutionStatus.Evaluated,r.ExecutionStatus));
 }
 [Fact]public async Task Normal_terminal_waits_for_completed_observer_boundary()
 {
  var events=new ConcurrentQueue<EsDailyAuditEvent>();await using var sink=new EsDailyBoundedAuditSink((e,_)=>{events.Enqueue(e);return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true));},Options,AuditProcessedDecisionFixture.Limits);await sink.StartAsync();var s=Snapshot();var actual=AuditProcessedDecisionFixture.Results(s,1).ToImmutableArray();
  await sink.BeginWorkflowAsync(s,default);await sink.RecordAsync(s,actual[0],default);await sink.DrainAsync();Assert.Empty(events.OfType<EsDailyStrategyEvaluationFinalizedEvent>());await sink.CompleteWorkflowAsync(s,actual,default);await sink.DrainAsync();Assert.Single(events.OfType<EsDailyStrategyEvaluationFinalizedEvent>());Assert.Equal(0,sink.Status.Dropped);
 }
 [Theory][InlineData(1,false)][InlineData(2,false)][InlineData(3,false)][InlineData(4,false)][InlineData(5,false)][InlineData(1,true)][InlineData(3,true)][InlineData(5,true)]
 public async Task Every_processed_decision_through_the_terminal_is_recorded_once(int count,bool error)
 {
  var events=new ConcurrentQueue<EsDailyAuditEvent>();await using var sink=new EsDailyBoundedAuditSink((e,_)=>{events.Enqueue(e);return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true));},Options,AuditProcessedDecisionFixture.Limits);
  await sink.StartAsync();var snapshot=Snapshot();var actual=AuditProcessedDecisionFixture.Results(snapshot,count,error);
  await sink.RecordSnapshotAsync(snapshot,default);foreach(var r in actual)await sink.RecordAsync(snapshot,r,default);await sink.DrainAsync();
  Assert.Equal(0,sink.Status.Dropped);Assert.Equal(count+2,events.Count);Assert.Equal(1,sink.Status.Finalized);
  var recorded=events.OfType<EsDailyStrategyPipelineDecisionRecordedEvent>().Select(e=>{using var d=e.ReadPayload(AuditProcessedDecisionFixture.Limits);return JsonSerializer.Deserialize<EsDailyOperatorResult>(d.RootElement.GetProperty("result"),EsDailySnapshotJson.CreateOptions())!;}).ToArray();
  Assert.Equal(actual.Select(r=>r.DecisionId),recorded.Select(r=>r.DecisionId));Assert.True(EsDailyProcessedDecisionSequence.Valid(recorded));
  using var final=events.OfType<EsDailyStrategyEvaluationFinalizedEvent>().Single().ReadPayload(AuditProcessedDecisionFixture.Limits);Assert.Equal(2,final.RootElement.GetProperty("schema").GetProperty("major").GetInt32());
  Assert.Equal(count,final.RootElement.GetProperty("terminalResults").GetArrayLength());
  foreach(var r in actual)await sink.RecordAsync(snapshot,r,default);await sink.DrainAsync();Assert.Equal(count+2,events.Count);
 }
 [Fact]public async Task A_stage_after_terminal_is_not_persisted_as_a_fabricated_downstream_decision()
 {
  var events=new ConcurrentQueue<EsDailyAuditEvent>();await using var sink=new EsDailyBoundedAuditSink((e,_)=>{events.Enqueue(e);return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true));},Options,AuditProcessedDecisionFixture.Limits);await sink.StartAsync();var s=Snapshot();
  var first=AuditProcessedDecisionFixture.Results(s,1)[0];await sink.RecordAsync(s,first,default);await sink.DrainAsync();
  var after=first with{Operator=EsDailyOperator.MarketCondition,DecisionId=Guid.NewGuid().ToString("D"),PreviousResults=[new(first.DecisionId,AuditProcessedDecisionFixture.Hash(first),first.Operator)]};await sink.RecordAsync(s,after,default);await sink.DrainAsync();
  Assert.Equal(3,events.Count);Assert.Equal(1,sink.Status.Finalized);Assert.Equal(1,sink.Status.Dropped);Assert.Contains(sink.Status.Diagnostics,d=>d.Category=="InvalidProcessedPrefix");
 }
 [Fact]public async Task Positive_partial_prefix_and_unconfirmed_terminal_do_not_finalize()
 {
  var events=new ConcurrentQueue<EsDailyAuditEvent>();await using var sink=new EsDailyBoundedAuditSink((e,_)=>{events.Enqueue(e);using var doc=e.ReadPayload(AuditProcessedDecisionFixture.Limits);return Task.FromResult(e is EsDailyStrategyPipelineDecisionRecordedEvent&&doc.RootElement.GetProperty("result").GetProperty("operator").GetString()=="MarketCondition"?new EsDailyAuditAppendReceipt(null,"Unconfirmed","Original terminal append is uncertain",true,true):new(true,null,null,true,true));},Options,AuditProcessedDecisionFixture.Limits);await sink.StartAsync();var s=Snapshot();var actual=AuditProcessedDecisionFixture.Results(s,2);
  await sink.RecordAsync(s,actual[0],default);await sink.DrainAsync();Assert.Equal(0,sink.Status.Finalized);await sink.RecordAsync(s,actual[1],default);await sink.DrainAsync();Assert.Equal(0,sink.Status.Finalized);Assert.Equal(1,sink.Status.AppendUnconfirmed);Assert.Empty(events.OfType<EsDailyStrategyEvaluationFinalizedEvent>());
 }
}
