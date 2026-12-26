using System.Buffers;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

public sealed partial class NativeFactsTests
{
 [Fact] public void Trading_activation_cannot_opt_in_to_fact_only_journal()
 {
  var state=State(false);var revision=state.Definition!.Revision;
  Assert.Throws<ArgumentException>(()=>Facts().Execute(state,new EsDailyOriginalAsymmetricDetector()));
  Assert.Equal(revision,state.Definition!.Revision);Assert.Empty(state.Events.OfType<EsDailyFramesObservedEvent>());
 }
 [Fact] public void Old_twelve_member_wire_defaults_to_original_mode_and_current_fact_wire_retains_receipt()
 {
  var current=Facts();var bytes=MessagePackSerializer.Serialize(current);var reader=new MessagePackReader(bytes);
  Assert.Equal(14,reader.ReadArrayHeader());var start=reader.Consumed;for(var i=0;i<12;i++)reader.Skip();
  var buffer=new ArrayBufferWriter<byte>();var writer=new MessagePackWriter(buffer);writer.WriteArrayHeader(12);
  writer.WriteRaw(bytes.AsSpan(checked((int)start),checked((int)(reader.Consumed-start))));writer.Flush();
  var old=MessagePackSerializer.Deserialize<ObserveEsDailyFramesCommand>(buffer.WrittenMemory);
  Assert.False(old.FactsOnly);Assert.Null(old.FactCalibrationReceiptSha256);
  var copy=MessagePackSerializer.Deserialize<ObserveEsDailyFramesCommand>(bytes);
  Assert.True(copy.FactsOnly);Assert.Equal(current.FactCalibrationReceiptSha256,copy.FactCalibrationReceiptSha256);
  Assert.Equal(EsDailySessionCommands.SourceFingerprint(current),EsDailySessionCommands.SourceFingerprint(copy));
 }
}
