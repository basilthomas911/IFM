using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

public sealed class BinaryRuntimeAuditTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static EsDailyAuditSinkOptions Options=>new(128,128L*1048576,128,8L*1048576,32,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(8));
 static readonly Guid Epoch=Guid.NewGuid();
 static EsDailyRuntimeGroupResult Group(int prefix=1,IEsDailyRuntimeSourceAudit? source=null)
 {
  var group=new EsDailyRuntimeCaptureOwner().Capture(new("BinaryUnit","Scope",Guid.NewGuid(),Epoch.ToString("D"),1,1,1),null,new EsDailyRuntimePreparedContext(Array.Empty<EsDailyRuntimePreparedBinding>()),sourceAudit:source);
  var decisions=ImmutableArray.CreateBuilder<EsDailyRuntimeDecision>();
  foreach(var snapshot in group.Snapshots){var previous=ImmutableArray<EsDailyRuntimeDecision>.Empty;
   for(var i=1;i<=prefix;i++){
    var d=new EsDailyRuntimeDecision{Snapshot=snapshot,Operator=(EsDailyOperator)i,BusinessDecision=i==prefix?EsDailyBusinessDecision.NotEligible:i==3?EsDailyBusinessDecision.Selected:i==4?EsDailyBusinessDecision.Composed:EsDailyBusinessDecision.Eligible,ReasonCode="UNIT.ACTUAL",Explanation="Actual evaluated prefix.",Previous=previous,Checks=[new("Exact","Performed","Typed evidence.",new EsDailyNumber(EsDailyNumericType.Decimal,"USD","Producer",ExactText:"0.1000000000000000000000000001"),1.25m,[])]};
    decisions.Add(d);previous=previous.Add(d);
   }
  }
  return new(group,decisions.ToImmutable(),4096);
 }
 static EsDailyBinaryAuditAppendReceipt Receipt(IReadOnlyList<EsDailyBinaryAuditEvaluation> rows)=>new(true,rows.Count,rows.Sum(r=>r.Decisions.Length),rows.Count,rows.Count*2+rows.Sum(r=>r.Decisions.Length),100,1,1);
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)]
 public void Original_runtime_identities_and_exact_actual_prefix_are_retained(int prefix)
 {
  var group=Group(prefix);var actual=EsDailyRuntimeBinaryAuditEvidence.Capture(group);
  Assert.Equal(4,actual.Length);
  foreach(var row in actual){var original=group.Group.Snapshots.Single(h=>h.Identity.SnapshotId==row.RuntimeSnapshotId);Assert.Equal(original.Identity.EvaluationId.ToString("D"),row.Snapshot.Identity.EvaluationId);Assert.Equal(group.Group.GroupId.ToString("D"),row.Snapshot.Identity.GroupId);Assert.Null(row.Snapshot.SnapshotHash);Assert.Equal(prefix,row.Decisions.Length);Assert.All(row.Decisions,d=>Assert.Empty(d.SnapshotHash));Assert.Equal(group.Decisions.Where(d=>ReferenceEquals(d.Snapshot,original)).Select(d=>d.DecisionId.ToString("D")),row.Decisions.Select(d=>d.DecisionId));Assert.True(EsDailyProcessedDecisionSequence.Valid(row.Decisions));}
  var typed=Assert.IsType<EsDailyCanonicalValue.Map>(actual[0].Decisions[0].Checks[0].Actual);Assert.Contains(typed.Entries,e=>e.Key=="ExactText"&&e.Value is EsDailyCanonicalValue.String s&&s.Value=="0.1000000000000000000000000001");
 }
 [Fact]public async Task Unbound_runtime_is_reported_unavailable_without_legacy_json_fallback(){var calls=0;await using var sink=new EsDailyBoundedAuditSink((_,_)=>{calls++;throw new Exception("Legacy must not run");},Options,Limits);await sink.StartAsync();Assert.False(sink.TryRecordRuntime(Group()));await sink.DrainAsync();Assert.Equal(0,calls);Assert.Equal(1,sink.Status.Dropped);Assert.Equal("LegacyJson.v1",sink.Status.AuditEncodingVersion);}
 [Fact]public async Task Slow_binary_writer_never_blocks_strategy_and_queued_groups_are_batched(){
  var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var sizes=new List<int>();
  await using var sink=new EsDailyBoundedAuditSink((_,_)=>throw new Exception("Legacy must not run"),Options,Limits);
  sink.BindBinaryRuntimeAppend(async(rows,token)=>{lock(sizes)sizes.Add(rows.Count);entered.TrySetResult();await release.Task.WaitAsync(token);return Receipt(rows);});await sink.StartAsync();
  Assert.True(sink.TryRecordRuntime(Group()));await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
  try{for(var i=0;i<20;i++)Assert.True(sink.TryRecordRuntime(Group()));Assert.Equal(21,sink.Status.RetainedItems);Assert.Equal(0,sink.Status.Committed);}finally{release.TrySetResult();}
  await sink.DrainAsync();Assert.Equal(84,sink.Status.Finalized);Assert.Equal(252,sink.Status.Committed);Assert.Equal(0,sink.Status.Dropped);Assert.Contains(sizes,n=>n>4);Assert.Equal(0,sink.Status.RetainedItems);Assert.Equal(EsDailyBinaryAuditCodec.Version,sink.Status.AuditEncodingVersion);Assert.Equal(sizes.Count,sink.Status.CommittedBatches);Assert.Equal(sizes.Count*100,sink.Status.EncodedBytes);Assert.Equal(sizes.Count,sink.Status.EncodeMilliseconds);Assert.Equal(sizes.Count,sink.Status.DatabaseMilliseconds);Assert.True(sink.Status.ActiveWriteMilliseconds>0);var active=sink.Status.ActiveWriteMilliseconds;await Task.Delay(25);Assert.Equal(active,sink.Status.ActiveWriteMilliseconds);
 }
 [Fact]public async Task Unconfirmed_binary_batch_never_reports_finalized(){await using var sink=new EsDailyBoundedAuditSink((_,_)=>throw new Exception(),Options,Limits);sink.BindBinaryRuntimeAppend((rows,_)=>Task.FromResult(Receipt(rows) with{Committed=false}));await sink.StartAsync();Assert.True(sink.TryRecordRuntime(Group()));await sink.DrainAsync();Assert.Equal(0,sink.Status.Finalized);Assert.Equal(12,sink.Status.AppendUnconfirmed);Assert.Equal(4,sink.Status.DeliveryUnconfirmed);Assert.Equal(0,sink.Status.CommittedBatches);Assert.Equal(0,sink.Status.EncodedBytes);Assert.Equal(0,sink.Status.ActiveWriteMilliseconds);}

 sealed record NativeAudit(EsDailyNativeMilestoneObservation Observation):IEsDailyRuntimeSourceAudit{public string ExtensionKey=>EsDailyNativeMilestonePublication.Version;public EsDailyCanonicalValue MaterializeValue()=>throw new Exception("Legacy JSON native exporter must not execute");}
 [Fact]public void Native_observation_is_captured_without_legacy_json_export_and_preserves_flat_tuple(){
  var observation=new EsDailyNativeMilestoneObservation(EsDailyNativeMilestonePublication.Version,"native-original",Guid.NewGuid(),Epoch,25,73,[new("Bull.First25Crossing",20,new(25,73,7469.50m))],false,true);
  var rows=EsDailyRuntimeBinaryAuditEvidence.Capture(Group(source:new NativeAudit(observation)));
  var extension=Assert.IsType<EsDailyCanonicalValue.Map>(rows[0].Snapshot.Extensions[EsDailyNativeMilestonePublication.Version]);var milestones=Assert.IsType<EsDailyCanonicalValue.List>(extension.Entries.Single(p=>p.Key=="Milestones").Value);var tuple=Assert.IsType<EsDailyCanonicalValue.Map>(milestones.Values.Single());Assert.Contains(tuple.Entries,p=>p.Key=="Ordinal"&&p.Value is EsDailyCanonicalValue.Integer n&&n.Value=="25");Assert.Contains(tuple.Entries,p=>p.Key=="Price"&&p.Value is EsDailyCanonicalValue.String n&&n.Value=="7469.50");
 }
 [Fact]public void Selection_payload_keeps_actual_group_assessments_and_original_decision_links(){
  var runtime=Group(3);var group=runtime.Group;
  var evidence=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimeSelectionGroup(group,group.Snapshots.Select(h=>new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimeParticipation(h,EsDailyParticipation.ExcludedKnownNoCandidate,"TS.ACTUAL","Actual exclusion.",[],runtime.Decisions.Where(d=>ReferenceEquals(d.Snapshot,h)&&d.Operator!=EsDailyOperator.TradeSelection).ToImmutableArray(),null)).ToImmutableArray(),[],[],null,[],[],"NoCandidate",100);
  var first=runtime.Decisions.First(d=>d.Operator==EsDailyOperator.TradeSelection);var payload=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimeSelectionPayload("Policy",false,false,null,null,"NoCandidate",evidence);
  runtime=runtime with{Decisions=runtime.Decisions.Select(d=>ReferenceEquals(d,first)?d with{Payload=payload}:d).ToImmutableArray()};
  var captured=EsDailyRuntimeBinaryAuditEvidence.Capture(runtime);var result=captured.SelectMany(e=>e.Decisions).Single(d=>d.DecisionId==first.DecisionId.ToString("D"));Assert.NotNull(result.GroupEvidence);Assert.Equal(4,result.GroupEvidence.Assessments.Length);Assert.NotNull(result.CandidateAssessment);Assert.Equal(first.Snapshot.Identity.EvaluationId.ToString("D"),result.CandidateAssessment.Identity.EvaluationId);Assert.All(result.GroupEvidence.Assessments.SelectMany(a=>a.UpstreamResults),r=>Assert.Empty(r.ContentSha256));Assert.Contains(result.Checks,c=>c.RuleCode=="Runtime.TypedPayload.v1");
 }
}

