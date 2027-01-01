using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;

public sealed class AuditTrackingAdmissionTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static EsDailyStrategySnapshot Snapshot()=>EsDailySnapshotCapture.Capture(new("audit-tracking","scope",Guid.NewGuid()),null,Limits)[0];
 static EsDailyOperatorResult[] Results(EsDailyStrategySnapshot s)=>AuditProcessedDecisionFixture.Results(s);
 static long Cost(EsDailyOperatorResult r)=>EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits).Length;
 static long Cost(EsDailyStrategySnapshot s){var id=Guid.NewGuid();return EsDailyAuditEventFactory.Create(new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),id.ToString("D"),s,"EvaluationRequested",[..Enum.GetValues<EsDailyOperator>()],null),id,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup(s.Identity.GroupId),s.Identity.EvaluationId,DateTime.UtcNow,Limits).PayloadUtf8.Length;}
 static EsDailyBoundedAuditSink Sink(long bytes,int count,ConcurrentQueue<EsDailyAuditEvent> events,bool uncertainFinal=false)=>new((e,_)=>
 {events.Enqueue(e);return Task.FromResult(uncertainFinal&&e is EsDailyStrategyEvaluationFinalizedEvent?new EsDailyAuditAppendReceipt(null,"Uncertain","Final response uncertainty",true,true):new(true,null,null,true,true));},
 new(64,64L*1048576,count,bytes,128,TimeSpan.FromSeconds(3),TimeSpan.FromMilliseconds(200),TimeSpan.FromSeconds(5)),Limits);
 static async Task Complete(EsDailyBoundedAuditSink sink,EsDailyStrategySnapshot s,EsDailyOperatorResult[] r){await sink.RecordSnapshotAsync(s,default);foreach(var x in r)await sink.RecordAsync(s,x,default);await sink.DrainAsync();}
 static async Task Record(EsDailyBoundedAuditSink sink,EsDailyStrategySnapshot s,EsDailyOperatorResult? r=null){if(r is null)await sink.RecordSnapshotAsync(s,default);else await sink.RecordAsync(s,r,default);await sink.DrainAsync();}
 static int OrderCount(EsDailyBoundedAuditSink sink)=>((Queue<string>)typeof(EsDailyBoundedAuditSink).GetField("stateOrder",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(sink)!).Count;
 [Fact]public async Task Growing_result_evicts_completed_old_state_and_preserves_current_duplicate_conflict_window()
 {
  var a=Snapshot();var ar=Results(a);var b=Snapshot();var br=Results(b);var events=new ConcurrentQueue<EsDailyAuditEvent>();
  var budget=Cost(a)+ar.Sum(Cost)+Cost(b)+Cost(br[0])-1;await using var sink=Sink(budget,8,events);await sink.StartAsync();
  await Complete(sink,a,ar);await Record(sink,b);Assert.Equal(2,sink.Status.RetainedEvaluations);await Record(sink,b,br[0]);
  Assert.Equal(0,sink.Status.Dropped);Assert.Equal(1,sink.Status.RetainedEvaluations);
  Assert.Contains(sink.Status.Diagnostics,d=>d.Category=="TrackingEvicted"&&d.EvaluationId==a.Identity.EvaluationId);
  foreach(var r in br.Skip(1))await Record(sink,b,r);Assert.Equal(2,sink.Status.Finalized);Assert.Equal(14,events.Count);
  await Complete(sink,b,br);Assert.Equal(14,events.Count);await Record(sink,b,br[0] with{Explanation="Conflicting immutable duplicate"});
  Assert.Equal(1,sink.Status.Dropped);Assert.Contains(sink.Status.Diagnostics,d=>d.Category=="ConflictingResult");
  Assert.Equal(14,events.Count);Assert.InRange(sink.Status.TrackingBytes,1,budget);Assert.Equal(1,OrderCount(sink));
 }
 [Fact]public async Task Byte_pressure_preserves_interleaved_partial_states_and_reports_overflow()
 {
  var a=Snapshot();var ar=Results(a);var b=Snapshot();var br=Results(b);var events=new ConcurrentQueue<EsDailyAuditEvent>();
  var budget=Cost(a)+Cost(ar[0])+Cost(b)+Cost(br[0])-1;await using var sink=Sink(budget,8,events);await sink.StartAsync();
  await Record(sink,a,ar[0]);await Record(sink,b);await Record(sink,b,br[0]);
  Assert.Equal(1,sink.Status.Dropped);Assert.Equal(2,sink.Status.RetainedEvaluations);Assert.DoesNotContain(sink.Status.Diagnostics,d=>d.Category=="TrackingEvicted");
  await Record(sink,a,ar[0]);await Record(sink,b);Assert.Equal(3,events.Count);Assert.Equal(0,sink.Status.Finalized);
  Assert.Equal(2,OrderCount(sink));Assert.InRange(sink.Status.TrackingBytes,1,budget);
 }
 [Fact]public async Task Current_partial_state_is_not_recreated_when_its_own_result_cannot_fit()
 {
  var s=Snapshot();var r=Results(s);var events=new ConcurrentQueue<EsDailyAuditEvent>();var budget=Cost(s)+Cost(r[0])+Cost(r[1])-1;
  await using var sink=Sink(budget,8,events);await sink.StartAsync();await Record(sink,s,r[0]);await Record(sink,s,r[1]);await Record(sink,s,r[0]);
  Assert.Equal(1,sink.Status.Dropped);Assert.Equal(2,events.Count);Assert.Equal(1,sink.Status.RetainedEvaluations);Assert.Equal(0,sink.Status.Finalized);
  Assert.DoesNotContain(sink.Status.Diagnostics,d=>d.Category=="TrackingEvicted");Assert.Equal(1,OrderCount(sink));
 }
 [Fact]public async Task Count_pressure_rejects_new_snapshot_without_evicting_partial_evaluation()
 {
  var a=Snapshot();var ar=Results(a);var b=Snapshot();var c=Snapshot();var events=new ConcurrentQueue<EsDailyAuditEvent>();
  await using var sink=Sink(8L*1048576,2,events);await sink.StartAsync();await Record(sink,a,ar[0]);await Record(sink,b);await Record(sink,c);await Record(sink,a,ar[0]);
  Assert.Equal(1,sink.Status.Dropped);Assert.Equal(3,events.Count);Assert.Equal(2,sink.Status.RetainedEvaluations);Assert.Equal(2,OrderCount(sink));
  Assert.DoesNotContain(sink.Status.Diagnostics,d=>d.Category=="TrackingEvicted");
 }
 [Fact]public async Task Uncertain_final_append_does_not_make_old_state_eligible_for_eviction()
 {
  var a=Snapshot();var ar=Results(a);var b=Snapshot();var br=Results(b);var events=new ConcurrentQueue<EsDailyAuditEvent>();
  var budget=Cost(a)+ar.Sum(Cost)+Cost(b)+Cost(br[0])-1;await using var sink=Sink(budget,8,events,true);await sink.StartAsync();await Complete(sink,a,ar);
  Assert.Equal(1,sink.Status.AppendUnconfirmed);Assert.Equal(0,sink.Status.Finalized);await Record(sink,b);await Record(sink,b,br[0]);await Complete(sink,a,ar);
  Assert.Equal(1,sink.Status.Dropped);Assert.Equal(8,events.Count);Assert.Equal(2,sink.Status.RetainedEvaluations);Assert.Equal(1,sink.Status.AppendUnconfirmed);
  Assert.DoesNotContain(sink.Status.Diagnostics,d=>d.Category=="TrackingEvicted");Assert.Equal(2,OrderCount(sink));
 }
 [Fact]public async Task Completed_eviction_preserves_fifo_survivors_and_bounds_queue_around_old_partial_state()
 {
  var partial=Snapshot();var events=new ConcurrentQueue<EsDailyAuditEvent>();await using var sink=Sink(8L*1048576,3,events);await sink.StartAsync();await Record(sink,partial);
  var completed=new List<string>();for(var i=0;i<100;i++){var s=Snapshot();completed.Add(s.Identity.EvaluationId);await Complete(sink,s,Results(s));
   Assert.InRange(sink.Status.RetainedEvaluations,1,3);Assert.Equal(sink.Status.RetainedEvaluations,OrderCount(sink));Assert.InRange(sink.Status.TrackingBytes,1,8L*1048576);}
  Assert.Equal(completed.Take(98),sink.Status.Diagnostics.Where(d=>d.Category=="TrackingEvicted").Select(d=>d.EvaluationId));
  var before=events.Count;await Record(sink,partial);Assert.Equal(before,events.Count);Assert.Equal(100,sink.Status.Finalized);Assert.Equal(0,sink.Status.Dropped);Assert.Equal(3,OrderCount(sink));
 }
}

