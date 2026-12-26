using MessagePack;
using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

public sealed partial class NativeFactsTests
{
 [Fact] public void Actual_capture_only_transition_records_original_native_identity_without_indicator_receipts_or_entry()
 {
  var state=State();var command=Facts();Assert.True(command.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);
  var fact=Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>());var frame=Assert.Single(fact.Frames);
  Assert.False(frame.SourceUnqualified);Assert.Equal(1347,frame.OriginalNativeOrdinal);Assert.Equal(Native,frame.OriginalNativeEpoch);
  Assert.Equal(command.FactCalibrationReceiptSha256,fact.FactCalibrationReceiptSha256);
  Assert.Equal(command.FactCalibrationReceiptSha256,state.Definition!.NativeFactCalibrationReceiptSha256);
  Assert.Equal(command.NativeCursor!.SourceIds[0],frame.OriginalNativeObservationId);Assert.Equal(1,frame.Ordinal);
  Assert.Equal((At.Ticks-DateTime.UnixEpoch.Ticks)*100+17,frame.EventNs);
  Assert.False(state.Definition!.SourceInputsIncomplete);Assert.NotNull(state.Definition.BullNative);Assert.Empty(state.Definition.Decisions);
  Assert.True(command.NativeCursor.IndicatorsUnavailable);Assert.False(command.NativeCursor.EntryAllowed);
  Assert.Equal(Guid.Empty,command.Frames[0].Indicators.EmaEventId);Assert.Equal(Guid.Empty,command.Frames[0].Indicators.AtrEventId);
 }
 [Fact] public void Legacy_unavailable_route_stays_unavailable_and_keeps_its_original_fingerprint()
 {
  var original=Facts() with{FactsOnly=false,FactCalibrationReceiptSha256=null};var state=State();
  var old=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((original.EntityId,original.SourceEpoch,original.NativeCursor! with{EntryAllowed=true},original.Frames))));
  Assert.Equal(old,EsDailySessionCommands.SourceFingerprint(original));Assert.True(original.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);
  Assert.True(state.Definition!.SourceInputsIncomplete);Assert.Null(state.Definition.BullNative);Assert.True(Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>()).Frames[0].SourceUnqualified);
 }
 [Fact] public void Later_batches_cannot_switch_mode_or_calibration_and_legacy_prefix_cannot_be_requalified()
 {
  var first=Facts();var next=TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyNativeCommandFactory.CreateFactsOnly(Session,Journal,[Source(1348)],[new(){Atr14=20}],new('b',64));
  var state=State();Assert.True(first.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);var revision=state.Definition!.Revision;
  Assert.Throws<InvalidOperationException>(()=>next.Execute(state,new EsDailyOriginalAsymmetricDetector()));
  Assert.Throws<InvalidOperationException>(()=>(next with{FactsOnly=false,FactCalibrationReceiptSha256=null}).Execute(state,new EsDailyOriginalAsymmetricDetector()));
  Assert.Equal(revision,state.Definition!.Revision);
  var legacy=State();Assert.True((first with{FactsOnly=false,FactCalibrationReceiptSha256=null}).Execute(legacy,new EsDailyOriginalAsymmetricDetector()).Success);
  Assert.Throws<InvalidOperationException>(()=>next.Execute(legacy,new EsDailyOriginalAsymmetricDetector()));
 }
 [Theory][InlineData("entry")][InlineData("recovery")][InlineData("receipt")][InlineData("native")][InlineData("atr")]
 public void Fact_mode_rejects_unfenced_or_missing_inputs_without_state_change(string fault)
 {
  var c=Facts();c=fault switch{"entry"=>c with{NativeCursor=c.NativeCursor! with{EntryAllowed=true}},"recovery"=>c with{AllowInputRecovery=true},"receipt"=>c with{FactCalibrationReceiptSha256=null},"native"=>c with{NativeCursor=null},_=>c with{Frames=[c.Frames[0] with{Indicators=new(){Atr14=double.NaN}}]}};
  var state=State();var before=state.Definition!.Revision;Assert.Throws<ArgumentException>(()=>c.Execute(state,new EsDailyOriginalAsymmetricDetector()));Assert.Equal(before,state.Definition!.Revision);Assert.Empty(state.Events.OfType<EsDailyFramesObservedEvent>());
 }
 [Fact] public void Duplicate_cannot_change_fact_mode_or_declared_calibration()
 {
  var c=Facts();var state=State();Assert.True(c.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);
  Assert.True(c.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);
  Assert.Throws<InvalidOperationException>(()=>(c with{FactCalibrationReceiptSha256=new('b',64)}).Execute(state,new EsDailyOriginalAsymmetricDetector()));
  Assert.Throws<InvalidOperationException>(()=>(c with{FactsOnly=false,FactCalibrationReceiptSha256=null}).Execute(state,new EsDailyOriginalAsymmetricDetector()));
 }
}
