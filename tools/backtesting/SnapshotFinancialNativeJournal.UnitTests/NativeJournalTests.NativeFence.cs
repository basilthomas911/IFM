using TomasAI.IFM.Application.MarketData.Rust.Replay;

public sealed partial class NativeJournalTests
{
 [Theory][InlineData("generation")][InlineData("epoch")][InlineData("time")][InlineData("kind")]
 public unsafe void Foreign_or_changed_actual_publication_retains_unconfirmed_input(string fault)
 {
  var f=new Fixture();var p=f.Native.Publications.First;
  switch(fault){case"generation":p.Source.GenerationLow^=1;break;case"epoch":p.Fields[22]^=1;break;case"time":p.Fields[63]++;break;default:p.Source.Kind=1;break;}
  f.Native.Publications=new(1,false,p,default);
  Assert.Throws<InvalidDataException>(()=>f.Epoch.Apply(f.Input));Assert.Equal(1,f.Native.Applies);Assert.Empty(f.Epoch.Acknowledged);
  Assert.Throws<InvalidOperationException>(()=>f.Epoch.Dispose());Assert.False(f.Native.Disposed);
 }
 [Fact] public void Even_an_empty_Apply_result_cannot_change_during_pending_retry()
 {
  var f=new Fixture();var actual=f.Native.Publications;f.Native.Publications=default;f.Epoch.Apply(f.Input);f.Native.Publications=actual;
  Assert.Throws<InvalidDataException>(()=>f.Epoch.Apply(f.Input));Assert.Empty(f.Epoch.Acknowledged);Assert.Equal(0,f.Native.Acks);
 }
}
