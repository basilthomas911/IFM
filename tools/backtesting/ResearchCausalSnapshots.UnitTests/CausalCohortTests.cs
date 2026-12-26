using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
public sealed class CausalCohortTests
{
 const long Second=1_000_000_000;
 [Fact]public void Atr10_is_independent_normal_period10_calculation_not_floor_or_atr14_alias()
 {
  var source=new CausalIndicators("ES20261218");FuturesAtrAccumulatorCheckpoint? expected=null;long start=CausalIndicators.Ns("2026-11-02T00:00:00Z");
  for(int n=0;n<240;n++){var range=n%7+1m;var bar=new EsDailyArchiveBar(start+n*300*Second,start+(n+1)*300*Second,6000,6000+range,6000-range,6000, start+n*300*Second+299*Second);source.Apply(bar);var observation=new FuturesTradeSessionBarReadModel{ContractId="ES20261218",TimeFrame=TimeFrameType.FiveMinutes,IntervalStartUtc=CausalIndicators.Utc(bar.StartNs),IntervalEndUtc=CausalIndicators.Utc(bar.EndNs),CalculatedAtUtc=CausalIndicators.Utc(bar.EndNs+Second),FirstMarketEventUtc=CausalIndicators.Utc(bar.StartNs),LastMarketEventUtc=CausalIndicators.Utc(bar.LastTradeNs),Open=bar.Open,High=bar.High,Low=bar.Low,Close=bar.Close,IsComplete=true,IsValid=true,LastSourceSequence=bar.EndNs};if(FuturesAtrWilderAccumulator.TryApply(observation,10,expected,out var result))expected=result.Checkpoint;}
  var cohort=source.CohortAt(start+240*300*Second+Second);Assert.NotNull(cohort);Assert.Equal(10,cohort.Atr10.PeriodLength);Assert.Equal(14,cohort.Atr14.PeriodLength);Assert.Equal(expected!.CurrentAtr,cohort.Atr10.CurrentAtr);Assert.NotEqual(cohort.Atr14.CurrentAtr,cohort.Atr10.CurrentAtr);Assert.NotEqual(10m,cohort.Atr10.CurrentAtr);Assert.Equal(cohort.Numeric.BarEndNs+Second,cohort.AvailableNs);Assert.Equal(Guid.Empty,cohort.Numeric.AtrEventId);
 }
 [Fact]public void Incomplete_or_unavailable_cohort_remains_absent(){var source=new CausalIndicators("ES20261218");Assert.Null(source.CohortAt(Second));var start=CausalIndicators.Ns("2026-11-02T00:00:00Z");for(int n=0;n<240;n++)source.Apply(new(start+n*300*Second,start+(n+1)*300*Second,6000,6001,5999,6000,start+n*300*Second+299*Second));var end=start+240*300*Second;Assert.Null(source.CohortAt(end+Second-1));Assert.NotNull(source.CohortAt(end+Second));source.Apply(new(end+300*Second,end+600*Second,6000,6001,5999,6000,end+599*Second));Assert.Null(source.CohortAt(end+601*Second));}
}