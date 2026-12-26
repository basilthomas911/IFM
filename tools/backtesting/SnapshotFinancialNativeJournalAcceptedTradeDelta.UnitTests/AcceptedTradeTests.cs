using Ifm.SnapshotFinancialNativeJournal;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
public sealed partial class NativeJournalTests
{
 [Theory][InlineData(2)][InlineData(3)]
 public async Task Accepted_native_trade_update_codes_both_require_commit_before_real_ACK(uint update)
 {
  var f=new Fixture();var publication=Publication(f.Native.Generation,f.Binding.NativeTradeEpoch);publication.Update=update;f.Native.Publications=new(1,false,publication,default);
  f.Epoch.Apply(f.Input);Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(1));Assert.Equal(0,f.Native.Acks);
  await f.Epoch.ConsumeAsync([f.Command()],default);Assert.Equal(1,f.Writer.Calls);f.Epoch.Acknowledge(1);Assert.Single(f.Epoch.Acknowledged);Assert.Equal(1,f.Native.Acks);
 }
 [Theory][InlineData(0)][InlineData(1)]
 public async Task Nonaccepted_native_trade_update_does_not_create_a_source_expectation(uint update)
 {
  var f=new Fixture();var p=Publication(f.Native.Generation,f.Binding.NativeTradeEpoch);p.Update=update;f.Native.Publications=new(1,false,p,default);f.Epoch.Apply(f.Input);
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Epoch.ConsumeAsync([f.Command()],default).AsTask());Assert.Equal(0,f.Writer.Calls);Assert.Empty(f.Epoch.Acknowledged);
 }
 [Fact]public async Task Quote_publication_containing_prior_trade_cannot_create_new_command_or_consumption()
 {
  var f=new Fixture();var p=Publication(f.Native.Generation,f.Binding.NativeTradeEpoch);p.Source.Kind=1;p.Update=1;f.Native.Publications=new(1,false,p,default);f.Epoch.Apply(f.Input);
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Epoch.ConsumeAsync([f.Command()],default).AsTask());Assert.Equal(0,f.Writer.Calls);
  f.Epoch.Acknowledge(1);Assert.Empty(Assert.Single(f.Epoch.Acknowledged).OriginalAssociations);
 }
}
