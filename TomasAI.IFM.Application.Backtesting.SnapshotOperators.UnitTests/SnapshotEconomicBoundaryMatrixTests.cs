using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
public sealed class SnapshotEconomicBoundaryMatrixTests
{
 static EsDailyStrategySnapshot Bull(){using var d=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.opening-group.json")));return JsonSerializer.Deserialize<EsDailyStrategySnapshot>(d.RootElement.GetProperty("snapshots")[0],EsDailySnapshotJson.CreateOptions())!;}
 static EsDailyField<EsDailyEventFact> NotYet()=>new(){Status=EsDailyFieldStatus.NotObserved,KnownThroughWatermark=Receipt()};
 [Theory][InlineData("atQ40","0.15")][InlineData("belowAtrQ40","0.25")][InlineData("belowEfficiencyQ40","0.25")][InlineData("atBothQ80","0.15")][InlineData("aboveOneQ80","0.15")][InlineData("atDownsideQ60","0.15")][InlineData("aboveDownsideQ60","0.25")]
 public void MorningBullGuardStrictAndInclusiveBoundaries(string variation,string expected)
 {
  var s=Bull();var p=s.MorningBull.Value!;var f=p.Features.Value! with{AtrRatio=F(1),ReversalEfficiency=F(1),VwapDistanceT=F(1),RthReturnT=F(1),First15DownsideT=F(1)};
  var q=p.Guard.Value! with{AtrQ40=F(1),EfficiencyQ40=F(1),VwapQ80=F(1),RthReturnQ80=F(1),DownsideQ60=F(1)};
  f=variation switch{"belowAtrQ40"=>f with{AtrRatio=F(double.BitDecrement(1))},"belowEfficiencyQ40"=>f with{ReversalEfficiency=F(double.BitDecrement(1))},"aboveOneQ80"=>f with{VwapDistanceT=F(double.BitIncrement(1))},"aboveDownsideQ60"=>f with{First15DownsideT=F(double.BitIncrement(1))},_=>f};
  var wave=p.Wave.Value!;s=s with{MorningBull=P(p with{Features=P(f),Guard=P(q),Wave=P(wave with{First25Crossing=wave.First15Crossing})})};
  var actual=EsDailySnapshotEconomicRules.Assess(s);Assert.True(actual.Candidate,actual.Explanation);Assert.Equal(decimal.Parse(expected,System.Globalization.CultureInfo.InvariantCulture),actual.EntryFraction);
 }
 [Fact]public void MorningBullBothStrictQ80ExcessesCloseBeforeMissingCrossing()
 {
  var s=Bull();var p=s.MorningBull.Value!;var q=p.Guard.Value!;var f=p.Features.Value! with{VwapDistanceT=F(2),RthReturnT=F(2)};
  s=s with{MorningBull=P(p with{Features=P(f),Guard=P(q with{VwapQ80=F(1),RthReturnQ80=F(1)}),Wave=P(p.Wave.Value! with{First15Crossing=new(),First25Crossing=new()})})};
  var result=EsDailySnapshotEconomicRules.Assess(s);Assert.Equal("MB.GUARD_OVEREXTENSION",result.ReasonCode);Assert.Equal(EsDailyOpportunityDisposition.ExcludedClosed,result.Disposition);
 }
 [Theory][InlineData(-1,false)][InlineData(0,true)][InlineData(1,true)]
 public void MorningBearAtrBoundaryHasNoGuardOrH2Dependency(int step,bool candidate)
 {
  var s=Input(EsDailyStrategyCode.MorningBear);var p=s.MorningBear.Value!;var atr=step<0?double.BitDecrement(10):step>0?double.BitIncrement(10):10;
  s=s with{MorningBear=P(p with{Wave=P(p.Wave.Value! with{FirstExtension=NotYet(),Replacement=NotYet()}),SignalIndicators=P(new EsDailyIndicatorFacts{Atr14=F(atr)})}),MorningBull=new(),Preparation=new()};
  var result=EsDailySnapshotEconomicRules.Assess(s);Assert.Equal(candidate,result.Candidate);if(!candidate)Assert.Equal(EsDailyOpportunityDisposition.MissedClosed,result.Disposition);
 }
 [Theory][InlineData(EsDailyStrategyCode.AfternoonBullFade,-1,true)][InlineData(EsDailyStrategyCode.AfternoonBullFade,0,false)][InlineData(EsDailyStrategyCode.AfternoonBullFade,1,false)][InlineData(EsDailyStrategyCode.AfternoonBearExtension,-1,false)][InlineData(EsDailyStrategyCode.AfternoonBearExtension,0,false)][InlineData(EsDailyStrategyCode.AfternoonBearExtension,1,true)]
 public void QualifiedPressureRejectsAtExactContinuationOrFadeEfficiency(EsDailyStrategyCode code,int step,bool keep)
 {
  var original=Bull().MorningBull.Value!;var s=Input(code);var fade=code==EsDailyStrategyCode.AfternoonBullFade;var wave=fade?s.AfternoonBullFade.Value!.Wave.Value!:s.AfternoonBearExtension.Value!.Wave.Value!;
  wave=wave with{Replacement=NotYet()};var boundary=fade?.5:.1;var efficiency=step<0?double.BitDecrement(boundary):step>0?double.BitIncrement(boundary):boundary;
  var pressure=original.Pressure.Value! with{Qualification=P("Qualified"),Activity=F(1),Efficiency=F(efficiency)};var history=original.History.Value! with{ClockId=wave.ClockId,Direction=wave.Direction,FailureSeverity=F(.5)};
  s=fade?s with{AfternoonBullFade=P(s.AfternoonBullFade.Value! with{Wave=P(wave),Pressure=P(pressure),History=P(history)})}:s with{AfternoonBearExtension=P(s.AfternoonBearExtension.Value! with{Wave=P(wave),Pressure=P(pressure),History=P(history)})};
  var result=EsDailySnapshotEconomicRules.Assess(s);Assert.Equal(keep,result.Candidate);if(!keep)Assert.Equal(EsDailyOpportunityDisposition.MissedClosed,result.Disposition);
 }
 [Fact]public void MissingMorningBearAtrAtCrossingClosesWithoutLaterRepair(){var s=Input(EsDailyStrategyCode.MorningBear);var p=s.MorningBear.Value!;s=s with{MorningBear=P(p with{Wave=P(p.Wave.Value! with{FirstExtension=NotYet(),Replacement=NotYet()})})};var result=EsDailySnapshotEconomicRules.Assess(s);Assert.Null(result.Candidate);Assert.Equal(EsDailyOpportunityDisposition.MissedClosed,result.Disposition);}
}

