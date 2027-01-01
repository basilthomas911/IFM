using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

/// <summary>Projects only retained producer facts; it never reads a resident latest head or accepted decision.</summary>
public static class EsDailyRetainedFactsSnapshotAdapter
{
 public static EsDailySnapshotSourceView? TryCreate(EsDailyRetainedSourceFacts facts,EsDailySnapshotCaptureTrigger trigger,EsDailyCanonicalLimits limits)=>facts.AvailableNs<=0||facts.Frame.OriginalSourceOrdinal is null?null:Create(facts,trigger,facts.AvailableNs,limits);
 public static EsDailySnapshotSourceView Create(EsDailyRetainedSourceFacts facts,EsDailySnapshotCaptureTrigger trigger,long actualAvailableNs,EsDailyCanonicalLimits limits)
  =>CreateCore(facts,trigger,actualAvailableNs,EsDailySnapshotCapture.Capture(trigger,null,limits).ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>s));
 public static EsDailySnapshotSourceView? TryCreateRuntimeFacts(EsDailyRetainedSourceFacts facts,EsDailySnapshotCaptureTrigger trigger)=>facts.AvailableNs<=0||facts.Frame.OriginalSourceOrdinal is null?null:CreateRuntimeFacts(facts,trigger,facts.AvailableNs);
 public static EsDailySnapshotSourceView CreateRuntimeFacts(EsDailyRetainedSourceFacts facts,EsDailySnapshotCaptureTrigger trigger,long actualAvailableNs)
 {using var hotPath=Runtime.EsDailyRuntimeHotPathScope.Enter();return CreateCore(facts,trigger,actualAvailableNs,Runtime.EsDailyRuntimeRoster.Strategies.ToImmutableDictionary(s=>s,s=>Runtime.EsDailyRuntimeCaptureOwner.MissingFacts(trigger,s,"Exact source view was not retained at capture.")));}
 static EsDailySnapshotSourceView CreateCore(EsDailyRetainedSourceFacts facts,EsDailySnapshotCaptureTrigger trigger,long actualAvailableNs,ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot> templates)
 {
  if(facts.AvailableNs<=0||actualAvailableNs!=facts.AvailableNs||facts.Frame.OriginalSourceOrdinal is null)throw new ArgumentException("Original source ordinal and actual availability receipt required; use missing source view otherwise.");
  var epoch=facts.SourceEpoch.ToString("D");var frame=facts.Frame;
  var originalOrdinal=frame.OriginalSourceOrdinal.Value;
  var watermark=new EsDailySourceReceipt{SourceEpoch=EsDailySnapshotCapture.Text(epoch),SourceOrdinal=N(originalOrdinal,"recordOrdinal"),KnownThroughOrdinal=N(originalOrdinal,"recordOrdinal"),KnownThroughNs=N(frame.EventNs,"nanoseconds"),AvailableNs=N(actualAvailableNs,"nanoseconds")};
  EsDailyField<EsDailyEventFact> Event(EsDailySourceTuple? value,bool complete)=>value is null?(complete?new(){Status=EsDailyFieldStatus.NotObserved,KnownThroughWatermark=watermark,Reason="Continuous retained source prefix from this DC proves no event through the captured ordinal."}:new(){Status=EsDailyFieldStatus.NotCaptured,Reason="No exact retained tuple; absence is not proof that the event never occurred."}):EsDailyField<EsDailyEventFact>.Present(new(){SourceOrdinal=N(value.Ordinal,"recordOrdinal"),EventNs=N(value.EventNs,"nanoseconds"),Price=D(value.Price)},watermark);
  EsDailyField<EsDailyWaveFacts> Wave(EsDailyWaveCheckpoint? wave,string clock)
  {
   if(wave is null)return new(){Status=EsDailyFieldStatus.NotCaptured,Reason="No retained wave; detector initialization/completeness is not certified."};
   var complete=wave.SourceFactsCompleteSinceDc==true&&wave.DcSourceTuple is not null&&originalOrdinal>=wave.DcSourceTuple.Ordinal;
   return EsDailyField<EsDailyWaveFacts>.Present(new(){ClockId=EsDailySnapshotCapture.Text(clock),Direction=EsDailySnapshotCapture.Text(wave.Direction==1?"Up":wave.Direction==-1?"Down":wave.Direction.ToString(CultureInfo.InvariantCulture)),
    Dc=wave.DcSourceTuple is null?new():EsDailyField<EsDailyEventFact>.Present(new(){SourceOrdinal=N(wave.DcSourceTuple.Ordinal,"recordOrdinal"),EventNs=N(wave.DcSourceTuple.EventNs,"nanoseconds"),Price=D(wave.DcSourceTuple.Price)},watermark),LockedThreshold=F(wave.Threshold,"points"),DcInRth=EsDailyField<EsDailyFlag>.Present(new(wave.RthDc)),
    First15Crossing=Event(wave.First15Crossing,complete),First25Crossing=Event(wave.First25Crossing,complete),FirstHalfCrossing=Event(wave.FirstHalfCrossing,complete),FirstExtension=Event(wave.FirstExtension,complete),Replacement=Event(wave.Replacement,complete),KnownThrough=EsDailyField<EsDailySourceReceipt>.Present(watermark)},watermark);
  }
  var bull=Wave(facts.BullWave,EsDailyNativeClockIdentity.Bull);var bear=Wave(facts.BearWave,EsDailyNativeClockIdentity.Bear);
  var guard=facts.BullWave?.GuardInput;
  var features=guard is null?EsDailyField<EsDailyMorningBullFeatures>.Missing("Original DC guard input was not retained."):EsDailyField<EsDailyMorningBullFeatures>.Present(new(){
   AtrRatio=F(guard.AtrRatio,"ratio"),ReversalEfficiency=F(guard.ReversalEfficiency,"ratio"),VwapDistanceT=F(guard.VwapDistanceT,"thresholds"),RthReturnT=F(guard.RthReturnT,"thresholds"),
   First15DownsideT=facts.BullWave?.First15DownsideT is {} downside?F(downside,"thresholds"):EsDailyField<EsDailyNumber>.Missing("First-.15 downside was not retained; no default is inferred."),
   PrecedingDownDc=EsDailyField<EsDailyEventFact>.Missing("Original preceding-down-DC tuple is not carried by this checkpoint; current Bear head is not substituted."),
   Derivation=EsDailyField<EsDailySourceReceipt>.Present(watermark with{SourceId=EsDailySnapshotCapture.Text("EsDailyWaveCheckpoint.GuardInput"),SourceVersion=EsDailySnapshotCapture.Text("OriginalNativeGuardScalars.v1"),EventNs=N(facts.BullWave!.DcNs,"nanoseconds"),SourceOrdinal=facts.BullWave.DcSourceTuple is {} tuple?N(tuple.Ordinal,"recordOrdinal"):new()})},watermark);
  var builder=templates.ToBuilder();
  foreach(var (target,snapshot) in templates)
  {
   var wave=target is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade?facts.BullWave:facts.BearWave;
   var current=Indicators(frame.Indicators);var dc=wave is null?new EsDailyField<EsDailyIndicatorFacts>():EsDailyField<EsDailyIndicatorFacts>.Present(Indicators(wave.Indicators));
   builder[target]=snapshot with{SnapshotHash=null,DcIndicators=dc,Trigger=EsDailyField<EsDailyTrigger>.Present(new(){Price=D(frame.Price),Size=N(frame.Size,"contracts")},watermark),
    MorningBull=target==EsDailyStrategyCode.MorningBull?EsDailyField<EsDailyMorningBullPayload>.Present(new(){Wave=bull,Features=features}):new(),
    MorningBear=target==EsDailyStrategyCode.MorningBear?EsDailyField<EsDailyMorningBearPayload>.Present(new(){Wave=bear,SignalIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(current)}):new(),
    AfternoonBullFade=target==EsDailyStrategyCode.AfternoonBullFade?EsDailyField<EsDailyAfternoonBullFadePayload>.Present(new(){Wave=bull}):new(),
    AfternoonBearExtension=target==EsDailyStrategyCode.AfternoonBearExtension?EsDailyField<EsDailyAfternoonBearExtensionPayload>.Present(new(){Wave=bear}):new()};
  }
  return new(epoch,originalOrdinal,actualAvailableNs,builder.ToImmutable());
 }
 static EsDailyField<EsDailyNumber> N(long value,string unit)=>EsDailySnapshotCapture.Number(value,unit);
 static EsDailyField<EsDailyNumber> D(decimal value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points","EsDailySourceFrame",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> F(double value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,unit,"EsDailyIndicatorEvidence",BitsHex:BitConverter.DoubleToUInt64Bits(value).ToString("x16",CultureInfo.InvariantCulture)));
 static EsDailyIndicatorFacts Indicators(EsDailyIndicatorEvidence source)=>new(){Ema20=F(source.Ema20,"points"),Ema50=F(source.Ema50,"points"),Ema200=F(source.Ema200,"points"),Atr14=F(source.Atr14,"points"),BarEndNs=N(source.BarEndNs,"nanoseconds"),PublishedNs=N(source.PublishedNs,"nanoseconds"),
  EmaReceipt=EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=OriginalGuid(source.EmaEventId),LogId=OriginalLog(source.EmaEventLogId)}),AtrReceipt=EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=OriginalGuid(source.AtrEventId),LogId=OriginalLog(source.AtrEventLogId)})};
 static EsDailyField<string> OriginalGuid(Guid value)=>value==Guid.Empty?EsDailyField<string>.Missing("Original generated-event identity was not retained."):EsDailySnapshotCapture.Text(value.ToString("D"));
 static EsDailyField<EsDailyNumber> OriginalLog(long value)=>value==0?EsDailyField<EsDailyNumber>.Missing("Original event-log identity was not retained."):value>0?N(value,"eventLogId"):N(value,"eventLogId") with{Status=EsDailyFieldStatus.SourceFault,Reason="Original event-log identity is negative."};
}
