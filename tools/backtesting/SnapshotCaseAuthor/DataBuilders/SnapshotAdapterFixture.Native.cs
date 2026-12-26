using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
internal static partial class SnapshotAdapterFixture
{
 static EsDailyStrategySnapshot Native(EsDailyStrategySnapshot s,EsDailyStrategyCode code)
 {
  var bull=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;var trail=code==EsDailyStrategyCode.MorningBear?40m:code==EsDailyStrategyCode.AfternoonBearExtension?15m:10m;
  var first=new EsDailyEventFact{SourceOrdinal=N(1407,"recordOrdinal"),EventNs=N(At),Price=D(Price(code))};
  var wave=new EsDailyWaveFacts{ClockId=P(bull?"Bull.ATRmax10":"Bear.Fixed15"),Direction=P(bull?"Up":"Down"),Dc=P(new EsDailyEventFact{SourceOrdinal=N(1400,"recordOrdinal"),EventNs=N(At-60_000_000_000),Price=D(6000m)}),LockedThreshold=D(bull?10m:15m),DcInRth=P(new EsDailyFlag(true)),First15Crossing=P(first),First25Crossing=P(first),FirstHalfCrossing=P(first),FirstExtension=P(first)};
  var capability=new EsDailySourceReceipt{SourceVersion=P(EsDailySnapshotCompositionPolicy.ProtectionCapabilityVersion),EventId=P("synthetic-capability-publication"),PayloadSha256=P(new string('1',64))};
  var protection=P(new EsDailyProtectionPolicy{TrailDistance=D(trail),DrawdownAmount=code==EsDailyStrategyCode.MorningBear?D(2000m,"USD"):new(),CapabilityReceipt=P(capability),OpeningCostTreatment=P("ActualFees")});
  return s with{MorningBull=code==EsDailyStrategyCode.MorningBull?P(new EsDailyMorningBullPayload{Wave=P(wave),Protection=protection}):new(),MorningBear=code==EsDailyStrategyCode.MorningBear?P(new EsDailyMorningBearPayload{Wave=P(wave),Protection=protection}):new(),AfternoonBullFade=code==EsDailyStrategyCode.AfternoonBullFade?P(new EsDailyAfternoonBullFadePayload{Wave=P(wave),Protection=protection}):new(),AfternoonBearExtension=code==EsDailyStrategyCode.AfternoonBearExtension?P(new EsDailyAfternoonBearExtensionPayload{Wave=P(wave),Protection=protection}):new()};
 }

}