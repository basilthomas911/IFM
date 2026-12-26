using System.Text.Json;
using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotNormalEventTransport;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class FinancialStartupEvidenceTests
{
 [Fact] public void Selected_actual_consumer_exposes_the_owned_task_inspection_contract()
 {
  var type=typeof(TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsJetStreamActorConsumer);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
  Assert.Equal(typeof(Task),type.GetField("_loopTask",flags)!.FieldType);Assert.Equal(typeof(Task[]),type.GetField("_dispatcherTasks",flags)!.FieldType);
 }
 [Fact] public async Task Snapshot_reads_twenty_actual_pending_receipts_with_sixteen_details_and_settles_nothing()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var frame=f.Work.BeginFrame(1);using(f.Work.EnterRoot(frame))
  {
   f.Work.ConfigureFrameReceiptLimit(frame,32);
   var work=Enumerable.Range(0,20).Select(i=>f.Work.RegisterDeferredWork(MessageOrigins.Capture(new object(),f.Clock),"ActualControlledOwner"+i)!).ToArray();foreach(var receipt in work)receipt.ConfirmAdmitted();
   var evidence=FinancialStartupFrameEvidence.Capture("BeforeJoin",frame,f.Work,JsonSerializer.SerializeToElement(new{ControlledNoServices=true}));
   Assert.Equal(frame.FrameId,evidence.ActualFrameId);Assert.Equal(frame.FrameId,evidence.Pending.FrameId);Assert.Equal(20,evidence.Pending.RegisteredPendingItems);Assert.Equal(16,evidence.Pending.Items.Count);Assert.True(evidence.Pending.Truncated);Assert.Equal(20,evidence.Usage.PendingReceipts);
   Assert.All(evidence.Pending.Items,item=>Assert.Equal("AdmittedAwaitingCompletion",item.Stage));Assert.Equal(20,f.Work.CaptureUsage().PendingReceipts);
   foreach(var receipt in work)receipt.ConfirmCompleted();var completed=FinancialStartupFrameEvidence.Capture("AfterControlledCompletion",frame,f.Work,evidence.ActualOwnership);
   Assert.Empty(completed.Pending.Items);Assert.Equal(0,completed.Usage.PendingReceipts);await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
 [Fact] public void Task_evidence_preserves_actual_fault_and_never_reports_pending_or_faulted_as_completed()
 {
  var pending=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Assert.Equal("WaitingForActivation",NormalEventTransportTaskEvidence.Capture(pending.Task).Status);
  var cause=new IOException("Controlled actual consumer task failure");var fault=Task.FromException(cause);var snapshot=NormalEventTransportTaskEvidence.Capture(fault);
  Assert.Equal("Faulted",snapshot.Status);Assert.Contains(cause.Message,snapshot.ActualFault);var error=Assert.Throws<InvalidOperationException>(()=>NormalEventTransportTaskEvidence.RequireNoActualFault(fault,[]));Assert.Same(cause,error.InnerException!.InnerException);
  NormalEventTransportTaskEvidence.RequireNoActualFault(pending.Task,[]);Assert.False(pending.Task.IsCompleted);pending.SetResult();
 }
}
