using TomasAI.IFM.Application.Backtesting.Replay;

public sealed partial class NativeJournalTests
{
 [Theory]
 [InlineData(0)]
 [InlineData(1)]
 [InlineData(99)]
 [InlineData(100)]
 public unsafe void ActualPublicationUsesCeilingKnowledgeInstantWithoutChangingRawNanoseconds(int remainder)
 {
  var fixture=new Fixture();
  var available=(At.Ticks-DateTime.UnixEpoch.Ticks)*100+200+remainder;
  fixture.Input.AvailableNs=available;
  var publication=Publication(fixture.Native.Generation,fixture.Binding.NativeTradeEpoch);
  var at=ReplayInputMerge.ClockInstant(available);
  publication.Fields[63]=(at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks);
  fixture.Native.Publications=new(1,false,publication,default);
  Assert.Equal(1u,fixture.Epoch.Apply(fixture.Input).Count);
  Assert.Equal(available,fixture.Input.AvailableNs);
  Assert.True(at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks>=available/100);
 }

 [Fact]
 public unsafe void FlooredNativeObservationCannotQualifySubTickInput()
 {
  var fixture=new Fixture();
  var publication=Publication(fixture.Native.Generation,fixture.Binding.NativeTradeEpoch);
  publication.Fields[63]=fixture.Input.AvailableNs/100;
  fixture.Native.Publications=new(1,false,publication,default);
  var error=Assert.Throws<InvalidDataException>(()=>fixture.Epoch.Apply(fixture.Input));
  Assert.Equal("NATIVE.JOURNAL.PUBLICATION_SCOPE",error.Message);
  Assert.True(fixture.Epoch.HasUnconfirmedFrame);
  Assert.Empty(fixture.Epoch.Acknowledged);
  Assert.Equal(0,fixture.Native.Acks);
  Assert.Equal(0,fixture.Writer.Calls);
 }
}
