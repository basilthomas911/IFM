using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class ColdCausalIndicatorTests
{
 const long S=1000000000;const long Start=1734649200000000000;
 static EsDailyArchiveBar Bar(int n){var p=6000m+n/4m;var start=Start+n*300*S;return new(start,start+300*S,p,p+2,p-1,p+1,start+299*S);}
 [Fact]public void Published_ATR_seeds_native_before_EMA200_without_claiming_missing_numbers_present(){var source=new CausalIndicators("ES20250321");for(int i=0;i<20;i++)source.Apply(Bar(i));var end=Bar(19).EndNs;Assert.Null(source.NativeAt(end+S-1));Assert.Null(source.CohortAt(end+S-1));var cohort=source.CohortAt(end+S)!;Assert.NotNull(cohort);Assert.Null(source.At(end+S));Assert.True(source.PresenceAt(end+S).Atr14);Assert.True(source.PresenceAt(end+S).Ema20);Assert.False(source.PresenceAt(end+S).Ema50);Assert.False(source.PresenceAt(end+S).Ema200);Assert.True(cohort.Atr14.CurrentAtr>0);Assert.True(cohort.Atr10.CurrentAtr>0);var fields=ResearchIndicatorSnapshotFields.Create(cohort,new('a',64),1);Assert.Equal(EsDailyFieldStatus.Present,fields.Atr14.Status);Assert.Equal(EsDailyFieldStatus.Present,fields.Ema20.Status);Assert.NotEqual(EsDailyFieldStatus.Present,fields.Ema50.Status);Assert.NotEqual(EsDailyFieldStatus.Present,fields.Ema200.Status);Assert.False(fields.Warm.Value!.Value);var gate=new EsDailyCausalNativeBootstrapGate(new EsDailyOriginalAsymmetricDetector());Assert.NotNull(gate.At(source.PresenceAt(end+S).Atr14).Advance("ES20250321",new(2024,12,20),CausalIndicators.Utc(end+S),6000,15,null));}
 [Fact]public void All_EMA_checkpoints_become_ready_only_after_genuine_200_completed_bars(){var source=new CausalIndicators("ES20250321");for(int i=0;i<199;i++)source.Apply(Bar(i));var before=Bar(198).EndNs+S;Assert.False(source.PresenceAt(before).Ema200);Assert.NotNull(source.CohortAt(before));source.Apply(Bar(199));var at=Bar(199).EndNs+S;Assert.True(source.PresenceAt(at).Ema200);Assert.NotNull(source.At(at));Assert.True(ResearchIndicatorSnapshotFields.Create(source.CohortAt(at)!,new('a',64),1).Warm.Value!.Value);}
}
