using System.Collections.Concurrent;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
public sealed class AuditTransportBurstTests
{
 [Theory][InlineData(1048576,false)][InlineData(4194304,true)]
 public async Task ThreeGroupBurstUsesActualFrozenCoreReservationAndNeverDisguisesDrops(int transportBytes,bool expectOverflow)
 {
  var limits=new EsDailyCanonicalLimits(128,transportBytes,100000);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var events=new ConcurrentQueue<EsDailyAuditEvent>();
  var options=new EsDailyAuditSinkOptions(1024,536870912,256,67108864,128,TimeSpan.FromSeconds(20),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(30));
  await using var sink=new EsDailyBoundedAuditSink(async(value,token)=>{entered.TrySetResult();await release.Task.WaitAsync(token);events.Enqueue(value);return new EsDailyAuditAppendReceipt(true,null,null);},options,limits);await sink.StartAsync();
  var snapshots=Enumerable.Range(0,3).SelectMany(_=>EsDailySnapshotCapture.Capture(new("ActualSinkBurst","three-groups",Guid.NewGuid()),null,limits)).ToArray();
  try{
   await sink.RecordSnapshotAsync(snapshots[0],default);await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
   foreach(var snapshot in snapshots){if(snapshot!=snapshots[0])await sink.RecordSnapshotAsync(snapshot,default);foreach(var stage in Enum.GetValues<EsDailyOperator>())await sink.RecordAsync(snapshot,new(){DecisionId=Guid.NewGuid().ToString("D"),Identity=snapshot.Identity,SnapshotHash=snapshot.SnapshotHash!,Operator=stage,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotApplicable,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="AuditBurstFixture.NotStrategyQualification",ReasonCode="RECORDER.FIXTURE",Explanation="A supplied legal recording tuple; no strategy is evaluated."},default);}
   Assert.InRange(sink.Status.RetainedBytes,1,options.MaximumBytes);Assert.Equal(expectOverflow,sink.Status.Dropped>0);
  }finally{release.TrySetResult();await sink.DrainAsync();}
  if(!expectOverflow){Assert.Equal(84,sink.Status.Committed);Assert.Equal(12,sink.Status.Finalized);Assert.Equal(0,sink.Status.Dropped);Assert.Equal(0,sink.Status.AppendUnconfirmed);Assert.Equal(0,sink.Status.UnjoinedAppends);Assert.Equal(84,events.Count);}else{Assert.True(sink.Status.Committed<84);Assert.True(sink.Status.Finalized<12);}
 }
 [Fact]public void OversizedCanonicalCommandIsRejectedBeforeAnEffectCallback()
 {
  var effects=0;var json=JsonSerializer.SerializeToElement(new{Payload=new string('x',1048576)});Assert.ThrowsAny<Exception>(()=>{_=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(json),new(128,1048576,100000));effects++;});Assert.Equal(0,effects);
 }
}
