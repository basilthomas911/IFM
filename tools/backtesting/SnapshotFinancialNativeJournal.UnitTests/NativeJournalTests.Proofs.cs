using Ifm.SnapshotFinancialNativeJournal;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed partial class NativeJournalTests
{
 [Fact] public async Task Actual_ACK_is_recorded_only_after_original_commit_and_preserves_three_distinct_ordinals()
 {
  var f=new Fixture();f.Epoch.Apply(f.Input);Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(1));Assert.Equal(0,f.Native.Acks);
  var source=f.Command();await f.Epoch.ConsumeAsync([source],default);await f.Epoch.ConsumeAsync([source],default);Assert.Equal(1,f.Writer.Calls);
  Assert.Equal(1407UL,f.Writer.ActualRawOrdinal);
  Assert.Empty(f.Epoch.Acknowledged);f.Epoch.Acknowledge(1);var ack=Assert.Single(f.Epoch.Acknowledged);
  Assert.Equal(1UL,ack.ActualApplySequence);Assert.Equal(1407UL,ack.OriginalRawOrdinal);Assert.Equal(1347,Assert.Single(ack.OriginalAssociations).NativeOrdinal);
  Assert.Equal(3,ack.OriginalAssociations[0].Committed.FramesObservedRevision);Assert.Equal(1,ack.OriginalAssociations[0].Committed.Frame.Ordinal);
  Assert.Equal(source.CommandId,ack.OriginalAssociations[0].Committed.Frame.OriginalNativeObservationId);Assert.Equal(f.Clock.ReplayFrameId,ack.ActualSourceReplayFrameId);
  Assert.Equal(1,f.Native.Acks);Assert.False(f.Epoch.HasUnconfirmedFrame);f.Epoch.Dispose();Assert.True(f.Native.Disposed);
 }
 [Fact] public async Task Inflight_original_write_blocks_ACK_until_its_actual_receipt_returns()
 {
  var f=new Fixture();var ready=new TaskCompletionSource<IReadOnlyList<EsDailyCommittedExitFrame>>(TaskCreationOptions.RunContinuationsAsynchronously);
  f.Writer.Write=_=>new(ready.Task);f.Epoch.Apply(f.Input);var source=f.Command();var writing=f.Epoch.ConsumeAsync([source],default).AsTask();
  Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(1));Assert.Equal(0,f.Native.Acks);
  ready.SetResult([f.Original(source)]);await writing;f.Epoch.Acknowledge(1);Assert.Single(f.Epoch.Acknowledged);
 }
 [Fact] public async Task Underlying_ACK_failure_cannot_create_a_receipt_or_dispose_uncertain_native_work()
 {
  var f=new Fixture();f.Epoch.Apply(f.Input);await f.Epoch.ConsumeAsync([f.Command()],default);f.Native.FailAck=true;
  Assert.Throws<IOException>(()=>f.Epoch.Acknowledge(1));Assert.Empty(f.Epoch.Acknowledged);Assert.Equal(0UL,f.Epoch.LastObservedAcknowledgedSequence);
  Assert.True(f.Epoch.HasUnconfirmedFrame);Assert.Throws<InvalidOperationException>(()=>f.Epoch.Dispose());Assert.False(f.Native.Disposed);
 }
 [Theory][InlineData("rawOrdinal")][InlineData("provider")][InlineData("price")]
 public async Task Command_identity_must_come_from_actual_publication_not_a_raw_or_provider_counter(string fault)
 {
  var f=new Fixture();f.Epoch.Apply(f.Input);var source=f.Command(fault=="rawOrdinal"?1407:1347);
  source=fault switch{"provider"=>source with{SourceCursor=source.SourceCursor! with{SourceSequence=123}},"price"=>source with{FuturesPrice=6001},_=>source};
  TomasAI.IFM.Shared.EventModelActor.MessageOrigins.ForPublication(source,f.Clock,causationId:Guid.NewGuid());
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Epoch.ConsumeAsync([source],default).AsTask());Assert.Equal(0,f.Writer.Calls);Assert.Equal(0,f.Native.Acks);
 }
 [Theory][InlineData("missing")][InlineData("revision")][InlineData("observation")][InlineData("epoch")][InlineData("unqualified")]
 public async Task Missing_or_changed_committed_original_blocks_ACK(string fault)
 {
  var f=new Fixture();f.Writer.Write=s=>{var original=f.Original(s[0]);original=fault switch{
   "revision"=>original with{FramesObservedRevision=0},"observation"=>original with{Frame=original.Frame with{OriginalNativeObservationId=Guid.NewGuid()}},
   "epoch"=>original with{JournalEpoch=Guid.NewGuid()},"unqualified"=>original with{Frame=original.Frame with{SourceUnqualified=true}},_=>original};
   return ValueTask.FromResult<IReadOnlyList<EsDailyCommittedExitFrame>>(fault=="missing"?[]:[original]);};
  f.Epoch.Apply(f.Input);await Assert.ThrowsAsync<InvalidDataException>(()=>f.Epoch.ConsumeAsync([f.Command()],default).AsTask());
  Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(1));Assert.Empty(f.Epoch.Acknowledged);Assert.Equal(0,f.Native.Acks);
 }
 [Fact] public void Changed_pending_input_and_frame_limit_fail_before_another_Apply()
 {
  var f=new Fixture(1);f.Native.Publications=default;f.Epoch.Apply(f.Input);var changed=f.Input;changed.Price++;
  Assert.Throws<InvalidDataException>(()=>f.Epoch.Apply(changed));Assert.Equal(1,f.Native.Applies);f.Epoch.Acknowledge(1);
  var next=f.Input;next.Sequence=2;next.Ordinal++;Assert.Throws<InvalidDataException>(()=>f.Epoch.Apply(next));Assert.Equal(1,f.Native.Applies);
 }
 [Fact] public async Task Old_command_cannot_be_dispatched_after_its_frame_is_ACKed()
 {
  var f=new Fixture();f.Epoch.Apply(f.Input);var source=f.Command();await f.Epoch.ConsumeAsync([source],default);f.Epoch.Acknowledge(1);
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Epoch.ConsumeAsync([source],default).AsTask());Assert.Equal(1,f.Writer.Calls);
 }
}
