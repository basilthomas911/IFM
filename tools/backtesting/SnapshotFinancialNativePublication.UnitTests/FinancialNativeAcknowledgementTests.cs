using Ifm.SnapshotFinancialNativePublication;
using Ifm.SnapshotFinancialNativeJournal;
using System.Collections.Immutable;
public sealed class FinancialNativeAcknowledgementTests
{
 static NativeAcknowledgedJournalFrame Receipt(Guid? frame)=>new(7,11,13,17,19,23,new('a',64),[],[],frame);
 [Fact]public void Actual_latest_ack_binds_original_raw_sequence_and_optional_source_frame_without_inventing_one()
 {
  var frame=Guid.NewGuid();var empty=Receipt(null);FinancialNativeFramePublicationSink.RequireActualAcknowledgement(true,empty,empty,frame,11,7,7,false,0);Assert.Null(empty.ActualSourceReplayFrameId);
  var published=Receipt(frame);FinancialNativeFramePublicationSink.RequireActualAcknowledgement(true,published,published,frame,11,7,7,false,1);
 }
 [Theory][InlineData("notDrained")][InlineData("noActual")][InlineData("copy")][InlineData("foreignFrame")][InlineData("raw")][InlineData("sequence")][InlineData("lastSequence")][InlineData("pending")][InlineData("publishedWithoutFrame")][InlineData("negativeCount")]
 public void Foreign_unconfirmed_unjoined_or_fabricated_ack_cannot_release_the_original_lease(string fault)
 {
  var frame=Guid.NewGuid();var actual=Receipt(fault=="foreignFrame"?Guid.NewGuid():fault=="publishedWithoutFrame"?null:frame);var offered=fault=="copy"?actual with{}:actual;
  Assert.Throws<InvalidDataException>(()=>FinancialNativeFramePublicationSink.RequireActualAcknowledgement(fault!="notDrained",fault=="noActual"?null:actual,offered,frame,fault=="raw"?12UL:11UL,fault=="sequence"?8UL:7UL,fault=="lastSequence"?8UL:7UL,fault=="pending",fault=="publishedWithoutFrame"?1:fault=="negativeCount"?-1:0));
 }
}
