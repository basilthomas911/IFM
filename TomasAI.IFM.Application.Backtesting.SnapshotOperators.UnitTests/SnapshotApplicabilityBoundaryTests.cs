using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
public sealed class SnapshotApplicabilityBoundaryTests
{
 [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void EachTargetUsesOriginalSignalStartInclusiveEndExclusive(EsDailyStrategyCode code)
 {
  var s=Input(code);var bull=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
  s=s with{InstrumentSession=P(s.InstrumentSession.Value! with{Windows=P(new EsDailyWindowRoster{Items=[new(){WindowId=P(code+".1"),StartNs=N(At),EndNs=N(At+100)}]})}),DcIndicators=P(new EsDailyIndicatorFacts{Warm=P(new EsDailyFlag(true)),Valid=P(new EsDailyFlag(true)),Ema20=F(bull?3:1),Ema50=F(2),Ema200=F(bull?1:3)})};
  foreach(var (offset,expected) in new[]{(-1L,EsDailyBusinessDecision.NotApplicable),(0L,EsDailyBusinessDecision.Eligible),(99L,EsDailyBusinessDecision.Eligible),(100L,EsDailyBusinessDecision.NotApplicable)}){
   var at=s with{ObservationCut=P(s.ObservationCut.Value! with{SignalCreatedNs=N(At+offset),ReceivedNs=N(At+10_000)})};var r=EsDailySnapshotStages.Regime(at);Assert.True(r.Decision==expected,code+" boundary "+offset+": "+r.Explanation);
  }
 }
 [Fact]public void BearExtensionExactSecondWindowBoundaryQualifiesWithoutGapOrReset()
 {
  var code=EsDailyStrategyCode.AfternoonBearExtension;var s=Input(code);s=s with{InstrumentSession=P(s.InstrumentSession.Value! with{Windows=P(new EsDailyWindowRoster{Items=[new(){WindowId=P(code+".1"),StartNs=N(At),EndNs=N(At+100)},new(){WindowId=P(code+".2"),StartNs=N(At+100),EndNs=N(At+200)}]})}),DcIndicators=P(new EsDailyIndicatorFacts{Warm=P(new EsDailyFlag(true)),Valid=P(new EsDailyFlag(true)),Ema20=F(1),Ema50=F(2),Ema200=F(3)})};
  Assert.Equal(EsDailyBusinessDecision.Eligible,EsDailySnapshotStages.Regime(s with{ObservationCut=P(s.ObservationCut.Value! with{SignalCreatedNs=N(At+100)})}).Decision);
  Assert.Equal(EsDailyBusinessDecision.NotApplicable,EsDailySnapshotStages.Regime(s with{ObservationCut=P(s.ObservationCut.Value! with{SignalCreatedNs=N(At+200)})}).Decision);
 }
 [Theory][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void EarlierAfternoonExtensionCannotBecomeNewAtWindowBoundary(EsDailyStrategyCode code)
 {
  var s=Input(code);var wave=code==EsDailyStrategyCode.AfternoonBullFade?s.AfternoonBullFade.Value!.Wave.Value!:s.AfternoonBearExtension.Value!.Wave.Value!;
  wave=wave with{Replacement=new(){Status=EsDailyFieldStatus.NotObserved,KnownThroughWatermark=Receipt()},FirstExtension=P(wave.FirstExtension.Value! with{SourceOrdinal=N(1406,"recordOrdinal")})};
  s=code==EsDailyStrategyCode.AfternoonBullFade?s with{AfternoonBullFade=P(s.AfternoonBullFade.Value! with{Wave=P(wave)})}:s with{AfternoonBearExtension=P(s.AfternoonBearExtension.Value! with{Wave=P(wave)})};
  var r=EsDailySnapshotEconomicRules.Assess(s);Assert.Equal("TS.MISSED_FIRST_EVENT",r.ReasonCode);Assert.Equal(EsDailyOpportunityDisposition.MissedClosed,r.Disposition);
 }
}
