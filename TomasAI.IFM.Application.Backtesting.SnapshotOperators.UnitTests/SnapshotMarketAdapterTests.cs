using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using static SnapshotAdapterFixture;
public sealed class SnapshotMarketAdapterTests
{
 [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void EveryTargetUsesActualSnapshotMarketAdapterWithoutDcEmaRecapture(EsDailyStrategyCode code){var s=Input(code);var output=new EsDailySnapshotMarketPolicy().Assess(s with{DcIndicators=new()});Assert.True(output.Decision==EsDailyBusinessDecision.Eligible,output.Explanation);}
 [Theory][InlineData(true)][InlineData(false)]
 public void FeedRestrictionMatchesLegacyV3DataQuality(bool healthy){var s=Input();s=s with{Market=P(s.Market.Value! with{FeedHealthy=P(new EsDailyFlag(healthy))})};var result=new EsDailySnapshotMarketPolicy().Assess(s);Assert.Equal(DailyFuturesMarketMath.DataQualityUsable(true,true,!healthy),result.Decision==EsDailyBusinessDecision.Eligible);if(!healthy){Assert.Equal("MC.FEED_UNHEALTHY",result.ReasonCode);Assert.Contains(result.Checks,c=>c.RuleCode=="MC.FEED_SUITABILITY"&&c.Actual is EsDailyCanonicalValue.Boolean{Value:false});}}
 [Fact]public void MarketDoesNotAddSpreadDepthBlackoutOrAtr10Veto(){var s=Input(EsDailyStrategyCode.MorningBear);var m=s.Market.Value!;s=s with{Market=P(m with{Bid=D(Price(s.Identity.StrategyCode)-10),BidSize=D(0),AskSize=D(0),CurrentIndicators=P(m.CurrentIndicators.Value! with{Atr14=F(Math.BitDecrement(10d))}),EconomicEvents=P(new EsDailyEconomicEventRoster{Items=[new(){Kind=P("Elevated"),Severity=P("High"),StartNs=N(At-1),EndNs=N(At+1_000_000_000)}]})})};var result=new EsDailySnapshotMarketPolicy().Assess(s);Assert.True(result.Decision==EsDailyBusinessDecision.Eligible,result.Explanation);}
 [Theory][InlineData(4_999_999_999L,true)][InlineData(5_000_000_000L,false)]
 public void MaximumAgeEqualityIsStale(long age,bool eligible){var s=Input();var cut=s.ObservationCut.Value!;s=s with{ObservationCut=P(cut with{SignalCreatedNs=N(At-age),OriginalCreatedOnNs=N(At-age)})};Assert.Equal(eligible,new EsDailySnapshotMarketPolicy().Assess(s).Decision==EsDailyBusinessDecision.Eligible);}
 [Fact]public void TruthfulPublicationBeforeBarEndWithinCapturedSkewPasses(){var s=Input();var cohort=s.Market.Value!.CurrentIndicators.Value!;Assert.True(long.Parse(cohort.PublishedNs.Value!.ExactText!)<long.Parse(cohort.BarEndNs.Value!.ExactText!));var result=new EsDailySnapshotMarketPolicy().Assess(s);Assert.True(result.Decision==EsDailyBusinessDecision.Eligible,result.Explanation);}
 [Fact]public void MissingAgeIsNotPermissiveDefault(){var s=Input();s=s with{Configuration=P(s.Configuration.Value! with{QuoteMaximumAge=new()})};Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotMarketPolicy().Assess(s).Decision);}
 [Fact]public void UnsupportedCodeOwnedVersionFailsClosed(){var s=Input();s=s with{Extensions=s.Extensions.Remove("ES.Daily.ResolvedMarketCalculationPolicy.v1")};Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotMarketPolicy().Assess(s).Decision);}
}
