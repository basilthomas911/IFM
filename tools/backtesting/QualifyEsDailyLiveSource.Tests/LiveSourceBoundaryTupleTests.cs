using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Framework.MarketData.DataBento;
using Xunit;

public sealed class LiveSourceBoundaryTupleTests
{
 const long Ns=1_798_718_400_123_456_789;
 static LivePrefixTrade Row(long ordinal=1,long sequence=77,long receive=Ns+31,decimal price=7500m,long size=2)
  =>new(ordinal,Ns,receive,sequence,price,size,Guid.NewGuid(),0);
 static LiveRawTradeTail Tail(LivePrefixTrade row)=>new(row.EventNs,row.ReceiveNs,row.SourceSequence,1,123,row.Price,row.Size);
 static TradeRecord64 Wire(LivePrefixTrade row,ushort publisher=1,uint instrument=123,byte action=(byte)'T')
  =>new(new(instrument,publisher,MarketRecordKind.Trade,0,row.EventNs,row.ReceiveNs,checked((uint)row.SourceSequence)),(long)(row.Price*1_000_000_000m),(uint)row.Size,action,0,0);

 [Fact]public void Same_nanosecond_distinct_sequences_authenticate_unique_tail()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  Assert.False(boundary.AcceptTrade(Wire(old)));Assert.False(boundary.TailMatched);
  Assert.False(boundary.AcceptTrade(Wire(tail)));Assert.True(boundary.TailMatched);
  boundary.CompleteReplay();Assert.True(boundary.ReplayComplete);
 }
 [Fact]public void Exact_tail_can_be_first_overlap_returned_by_source()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  Assert.False(boundary.AcceptTrade(Wire(tail)));boundary.CompleteReplay();Assert.True(boundary.ReplayComplete);
 }
 [Theory][InlineData(2)][InlineData(3)]
 public void Full_coordinates_distinguish_shared_timestamp_and_sequence(int field)
 {
  var old=Row();var tail=Row(2,receive:field==1?Ns+32:Ns+31,price:field==2?7500.25m:7500m,size:field==3?3:2);
  var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  Assert.False(boundary.AcceptTrade(Wire(old)));Assert.False(boundary.AcceptTrade(Wire(tail)));boundary.CompleteReplay();
 }
 [Fact]public void Exact_duplicate_cannot_be_disambiguated_by_local_identity_or_ordinal()
 {
  var old=Row();var duplicate=old with{Ordinal=2,SourceIdentity=Guid.NewGuid()};
  Assert.Throws<InvalidDataException>(()=>new LiveSourceBoundary([old,duplicate],Tail(duplicate)));
 }
 [Fact]public void Unknown_same_timestamp_tuple_cannot_authenticate_boundary()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(Row(sequence:79))));Assert.False(boundary.TailMatched);
 }
 [Fact]public void Repeated_known_overlap_is_rejected_before_tail()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  boundary.AcceptTrade(Wire(old));Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(old)));
 }
 [Fact]public void Out_of_order_known_overlap_is_rejected()
 {
  var first=Row();var second=Row(2,78);var tail=Row(3,79);var boundary=new LiveSourceBoundary([first,second,tail],Tail(tail));
  boundary.AcceptTrade(Wire(second));Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(first)));
 }
 [Fact]public void Known_overlap_cannot_be_reintroduced_after_tail()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  boundary.AcceptTrade(Wire(tail));Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(old)));
 }
 [Fact]public void Known_overlap_without_exact_tail_cannot_complete_replay()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  boundary.AcceptTrade(Wire(old));Assert.Throws<InvalidDataException>(boundary.CompleteReplay);
 }
 [Theory][InlineData((ushort)2,(uint)123)][InlineData((ushort)1,(uint)124)]
 public void Foreign_wire_context_cannot_match_known_coordinates(ushort publisher,uint instrument)
 {
  var row=Row();var boundary=new LiveSourceBoundary([row],Tail(row));
  Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(row,publisher,instrument)));
 }
 [Fact]public void New_unseen_same_timestamp_trade_after_tail_is_not_dropped()
 {
  var old=Row();var tail=Row(2,78);var boundary=new LiveSourceBoundary([old,tail],Tail(tail));
  boundary.AcceptTrade(Wire(tail));Assert.True(boundary.AcceptTrade(Wire(Row(3,79))));boundary.CompleteReplay();
 }
 [Fact]public void Boundary_conflict_preserves_numeric_expected_and_actual_coordinates()
 {
  var row=Row();var boundary=new LiveSourceBoundary([row],Tail(row));
  var error=Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(row with{SourceSequence=row.SourceSequence+1})));
  Assert.StartsWith("LIVE.REPLAY_PREFIX_TAIL_CONFLICT[Sequence]",error.Message);
  Assert.Contains("actualReceiveNs="+row.ReceiveNs,error.Message);Assert.Contains("expectedReceiveNs="+row.ReceiveNs,error.Message);
  Assert.Contains("actualEventNs="+row.EventNs,error.Message);Assert.Contains("actualSequence="+(row.SourceSequence+1),error.Message);
  Assert.Contains("knownOverlapCount=1",error.Message);Assert.False(boundary.TailMatched);
 }
 [Fact]public void Genuine_31_nanosecond_receipt_difference_keeps_exact_exchange_identity_and_both_receipts()
 {
  var row=new LivePrefixTrade(1,1798731471035184861,1798731471035419558,28768442,7321m,1,Guid.NewGuid(),0);
  var tail=new LiveRawTradeTail(row.EventNs,row.ReceiveNs,row.SourceSequence,1,42140860,row.Price,row.Size);
  var boundary=new LiveSourceBoundary([row],tail);var replay=row with{ReceiveNs=1798731471035419527};
  Assert.False(boundary.AcceptTrade(Wire(replay,instrument:42140860)));boundary.CompleteReplay();
  Assert.Equal(LiveSourceBoundary.IdentityModel,boundary.Attestation!.BoundaryIdentityModel);
  Assert.Equal(row.ReceiveNs,boundary.Attestation.OriginalPrefixTail.ReceiveNs);Assert.Equal(replay.ReceiveNs,boundary.Attestation.MatchedReplayTail.ReceiveNs);
  Assert.Equal(-31,boundary.Attestation.ReceiveTimestampDeltaNs);Assert.Equal(tail.EventNs,boundary.Attestation.MatchedReplayTail.EventNs);
 }
 [Fact]public void Different_receiver_observations_cannot_disambiguate_the_same_exchange_key()
 {
  var row=Row();var duplicate=row with{Ordinal=2,ReceiveNs=row.ReceiveNs+31,SourceIdentity=Guid.NewGuid()};
  Assert.Throws<InvalidDataException>(()=>new LiveSourceBoundary([row,duplicate],Tail(duplicate)));
 }
 [Fact]public void Receipt_before_exchange_event_still_rejects_without_a_tolerance()
 {
  var row=Row();var boundary=new LiveSourceBoundary([row],Tail(row));
  Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(row with{ReceiveNs=row.EventNs-1})));
  Assert.False(boundary.TailMatched);Assert.Null(boundary.Attestation);
 }
 [Fact]public void Correction_cannot_match_an_existing_new_trade_exchange_key()
 {
  var row=Row();var boundary=new LiveSourceBoundary([row],Tail(row));
  Assert.Throws<InvalidDataException>(()=>boundary.AcceptTrade(Wire(row,action:(byte)'C')));Assert.False(boundary.TailMatched);
 }
}
