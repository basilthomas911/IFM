using System.Buffers;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public class BoundedOriginalSourceTests
{
 static EsDailyJournalReadLimits Limits()=>new(2048,64,2,8192,1048576,2097152,8388608,67108864,32,100000);
 static readonly EsDailySessionEntityId Session=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","ControlledCodec");static readonly Guid Journal=Guid.NewGuid(),Native=Guid.NewGuid();
 static EsDailyFramesObservedEvent Event(long before=0)=>new(){Id=Guid.NewGuid(),EntityId=Session,SourceEpoch=Journal,PreviousOrdinal=before,PreviousNs=before*100,NativeCursor=new("GLBX.MDP3",1,2,Native,100+before,100+before,[Guid.NewGuid()]),Frames=[new(before+1,(before+1)*100,6000,1,false,1,false,0)]};
 static EsDailyBoundedSourceRow Row(EsDailyFramesObservedEvent e,long revision,bool compressed=false){var bytes=new TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec(compressed).Serialize(e);return new(1000+revision,revision,true,bytes,bytes.Length,false);}
 [Theory][InlineData(false)][InlineData(true)]public void Real_original_codec_roundtrips_ordinary_and_compressed_events_under_explicit_caps(bool compressed){var e=Event();var row=Row(e,1,compressed);var copy=EsDailyBoundedFrameEvent.Decode(row,Limits(),2048);Assert.Equal(row.EventLogId,copy.EventId);Assert.Equal(e.Id,copy.Id);Assert.Equal(e.Frames,copy.Frames);}
 [Fact]public void Huge_array_header_is_rejected_before_the_typed_frame_array_allocation()
 {
  _=EsDailyBoundedFrameEvent.Decode(Row(Event(),1),Limits(),2048);var buffer=new ArrayBufferWriter<byte>();var writer=new MessagePackWriter(buffer);writer.WriteArrayHeader(3);writer.Write(1);writer.Write(false);writer.WriteArrayHeader(14);for(var key=0;key<8;key++)writer.WriteNil();writer.WriteArrayHeader(500000);for(var i=0;i<500000;i++)writer.WriteNil();for(var key=9;key<14;key++)writer.WriteNil();writer.Flush();var bytes=buffer.WrittenSpan.ToArray();var row=new EsDailyBoundedSourceRow(1,1,true,bytes,bytes.Length,false);var before=GC.GetAllocatedBytesForCurrentThread();Assert.Throws<InvalidDataException>(()=>EsDailyBoundedFrameEvent.Decode(row,Limits(),2048));Assert.True(GC.GetAllocatedBytesForCurrentThread()-before<2000000,"A huge typed frame array must not be allocated.");
 }
 [Fact]public void Compressed_expansion_is_bounded_before_schema_inspection(){var row=Row(Event() with{AggregateId=new string('z',100000)},1,true);Assert.True(row.Payload!.Length<10000);Assert.ThrowsAny<Exception>(()=>EsDailyBoundedFrameEvent.Decode(row,Limits() with{MaximumDecodedEventBytes=4096},2048));}
 [Fact]public async Task Pages_skip_state_payloads_and_publish_only_a_complete_bounded_original_cut()
 {
  var source=Substitute.For<IEsDailyBoundedOriginalJournalReader>();source.Limits.Returns(Limits());source.HeadAsync(Session.CommandStream,Arg.Any<CancellationToken>()).Returns(4L);var first=Event();var second=Event(1);source.ReadAsync(Session.CommandStream,0,2,Arg.Any<CancellationToken>()).Returns(new EsDailyBoundedSourcePage(2,[new(1,1,false,null,0,false),Row(first,2)]));source.ReadAsync(Session.CommandStream,2,4,Arg.Any<CancellationToken>()).Returns(new EsDailyBoundedSourcePage(4,[new(3,3,false,null,0,false),Row(second,4)]));using var cursor=new EsDailyBoundedExitFrameCursor(source,Session,Journal);var result=await cursor.ReadAsync(default);Assert.Equal(2,result.Count);Assert.Equal(4,cursor.SourceRowsRead);Assert.Equal(2,cursor.FramesRead);await source.Received(1).ReadAsync(Session.CommandStream,0,2,Arg.Any<CancellationToken>());await source.Received(1).ReadAsync(Session.CommandStream,2,4,Arg.Any<CancellationToken>());
 }
 [Fact]public async Task Overlarge_head_is_rejected_before_any_payload_window_request(){var source=Substitute.For<IEsDailyBoundedOriginalJournalReader>();source.Limits.Returns(Limits());source.HeadAsync(Session.CommandStream,Arg.Any<CancellationToken>()).Returns(8193L);using var cursor=new EsDailyBoundedExitFrameCursor(source,Session,Journal);await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));Assert.DoesNotContain(source.ReceivedCalls(),c=>c.GetMethodInfo().Name==nameof(source.ReadAsync));}
 [Theory][InlineData(false)][InlineData(true)]public async Task Bounded_native_mapping_retains_actual_original_receipt_and_rejects_partial_identity(bool corrupt)
 {
  var observed=Guid.NewGuid();var original=Event();original=original with{Frames=[original.Frames[0] with{OriginalNativeEpoch=Native,OriginalNativeOrdinal=100,OriginalNativeObservationId=corrupt?null:observed}],NativeCursor=new("GLBX.MDP3",1,2,Native,100,100,[observed])};
  var source=Substitute.For<IEsDailyBoundedOriginalJournalReader>();source.Limits.Returns(Limits());source.HeadAsync(Session.CommandStream,Arg.Any<CancellationToken>()).Returns(1L);source.ReadAsync(Session.CommandStream,0,1,Arg.Any<CancellationToken>()).Returns(new EsDailyBoundedSourcePage(1,[Row(original,1)]));using var cursor=new EsDailyBoundedExitFrameCursor(source,Session,Journal);
  if(corrupt){await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));Assert.Equal(0,cursor.SourceRowsRead);Assert.Equal(0,cursor.FramesRead);Assert.Null(cursor.FindOriginalNative(Native,100,100));return;}
  await cursor.ReadAsync(default);var receipt=cursor.FindOriginalNative(Native,100,100)!;Assert.Equal(original.Id,receipt.FramesObservedId);Assert.Equal(1,receipt.FramesObservedRevision);Assert.Equal(1,receipt.Frame.Ordinal);Assert.Equal(100,receipt.Frame.OriginalNativeOrdinal);Assert.Null(cursor.FindOriginalNative(Native,1,100));
 }
 [Fact]public async Task A_later_page_gap_publishes_no_partial_frame_or_receipt_cut()
 {
  var source=Substitute.For<IEsDailyBoundedOriginalJournalReader>();source.Limits.Returns(Limits());source.HeadAsync(Session.CommandStream,Arg.Any<CancellationToken>()).Returns(3L);source.ReadAsync(Session.CommandStream,0,2,Arg.Any<CancellationToken>()).Returns(new EsDailyBoundedSourcePage(2,[new(1,1,false,null,0,false),Row(Event(),2)]));source.ReadAsync(Session.CommandStream,2,3,Arg.Any<CancellationToken>()).Returns(new EsDailyBoundedSourcePage(3,[]));using var cursor=new EsDailyBoundedExitFrameCursor(source,Session,Journal);await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));Assert.Equal(0,cursor.SourceRowsRead);Assert.Equal(0,cursor.FramesRead);
 }
 [Fact]public async Task Inconsistent_native_cursor_range_is_not_authenticated_from_one_matching_frame()
 {
  var observed=Guid.NewGuid();var original=Event();original=original with{Frames=[original.Frames[0] with{OriginalNativeEpoch=Native,OriginalNativeOrdinal=100,OriginalNativeObservationId=observed}],NativeCursor=new("GLBX.MDP3",1,2,Native,100,long.MaxValue,[observed])};var source=Substitute.For<IEsDailyBoundedOriginalJournalReader>();source.Limits.Returns(Limits());source.HeadAsync(Session.CommandStream,Arg.Any<CancellationToken>()).Returns(1L);source.ReadAsync(Session.CommandStream,0,1,Arg.Any<CancellationToken>()).Returns(new EsDailyBoundedSourcePage(1,[Row(original,1)]));using var cursor=new EsDailyBoundedExitFrameCursor(source,Session,Journal);await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));Assert.Null(cursor.FindOriginalNative(Native,100,100));Assert.Equal(0,cursor.FramesRead);
 }
}
