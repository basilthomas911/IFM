using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.ResearchCausalSnapshots;
public static class ResearchPressureSnapshotFields
{
 public static EsDailyStrategySnapshot Apply(EsDailyStrategySnapshot snapshot,HistoricalNativeSourceUpdate update,string sourceSha,string modelSha)
 {
  if(snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBear)return snapshot;var facts=update.PriceVolume is{} pv?EsDailyPriceVolume.Measure(pv,update.Facts.Frame.EventNs):null;var publication=new EsDailyFactOnlyNativePublication(update.Facts,snapshot.InstrumentSession.Value!.Contract.Value!,DateOnly.Parse(snapshot.InstrumentSession.Value.ValueDate.Value!),sourceSha,null,null,"ResearchCausalSource.v1",modelSha,update.OriginalPrefixComplete,PressureFacts:facts);var bull=snapshot.Identity.StrategyCode is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;var pressure=EsDailySnapshotPressurePublication.Create(publication,bull?update.Facts.BullWave?.Direction:update.Facts.BearWave?.Direction);
  if(pressure.Value?.Receipt.Value is{} receipt){var modeled=receipt with{SourceVersion=EsDailyField<string>.Present("ResearchCausalCompletedSecondPressure.v1"),ClockDomain=EsDailyField<string>.Present("HistoricalModeledAvailability.UTC")};pressure=pressure with{SourceReceipt=modeled,Value=pressure.Value with{Receipt=EsDailyField<EsDailySourceReceipt>.Present(modeled)}};}
  return snapshot.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>snapshot with{SnapshotHash=null,MorningBull=snapshot.MorningBull with{Value=snapshot.MorningBull.Value! with{Pressure=pressure}}},EsDailyStrategyCode.AfternoonBullFade=>snapshot with{SnapshotHash=null,AfternoonBullFade=snapshot.AfternoonBullFade with{Value=snapshot.AfternoonBullFade.Value! with{Pressure=pressure}}},_=>snapshot with{SnapshotHash=null,AfternoonBearExtension=snapshot.AfternoonBearExtension with{Value=snapshot.AfternoonBearExtension.Value! with{Pressure=pressure}}}};
 }
}
