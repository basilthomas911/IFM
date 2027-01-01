using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed class SnapshotEconomicTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 static EsDailyStrategySnapshot Opening(){using var d=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.opening-group.json")));return JsonSerializer.Deserialize<EsDailyStrategySnapshot>(d.RootElement.GetProperty("snapshots")[0],EsDailySnapshotJson.CreateOptions())!;}
 static EsDailyField<T> P<T>(T value)where T:class=>EsDailyField<T>.Present(value);
 [Fact]public void IndependentMorningBullInputIsProvisionalNeverSelected(){var result=EsDailySnapshotEconomicRules.Assess(Opening());Assert.True(result.Candidate);Assert.Equal(.15m,result.EntryFraction);Assert.Equal(EsDailyOpportunityDisposition.Candidate,result.Disposition);}
 [Fact]public void MissingPreparationCannotBecomeNoTrade(){var s=Opening();var result=EsDailySnapshotEconomicRules.Assess(s with{MorningBull=P(s.MorningBull.Value! with{Guard=new()})});Assert.Null(result.Candidate);Assert.Equal(EsDailyOpportunityDisposition.InputUnavailable,result.Disposition);}
 [Fact]public void NativeExtensionWinsOnSameRecord(){var s=Opening();var p=s.MorningBull.Value!;var wave=p.Wave.Value!;var result=EsDailySnapshotEconomicRules.Assess(s with{MorningBull=P(p with{Wave=P(wave with{FirstExtension=wave.First15Crossing})})});Assert.False(result.Candidate);Assert.Equal("TS.EXTENSION_PRECEDENCE",result.ReasonCode);}
 [Fact]public void EarlierCrossingIsMissedNotRetried(){var s=Opening();var cut=s.ObservationCut.Value!;var result=EsDailySnapshotEconomicRules.Assess(s with{ObservationCut=P(cut with{SourceOrdinal=P(cut.SourceOrdinal.Value! with{ExactText="1408"})})});Assert.False(result.Candidate);Assert.Equal(EsDailyOpportunityDisposition.MissedClosed,result.Disposition);}
 [Fact]public void OutsideWindowStopsBeforeMissingGuard(){var s=Opening();var cut=s.ObservationCut.Value!;s=s with{ObservationCut=P(cut with{SignalCreatedNs=P(cut.SignalCreatedNs.Value! with{ExactText="1793808000000000000"})}),MorningBull=new(),DcIndicators=new()};Assert.Equal(EsDailyBusinessDecision.NotApplicable,EsDailySnapshotStages.Regime(s).Decision);}
 [Fact]public void OpportunityIdentityIgnoresPolicyWindowChanges(){var s=Opening();var original=EsDailySnapshotStages.OpportunityKey(s,Limits);Assert.NotNull(original);var changed=s with{Configuration=new(),InstrumentSession=P(s.InstrumentSession.Value! with{Windows=new()})};Assert.Equal(original,EsDailySnapshotStages.OpportunityKey(changed,Limits));}
 [Theory][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void OtherTargetsUseTheirOwnNativeEntryFacts(EsDailyStrategyCode code)
 {
  var s=Opening();var mb=s.MorningBull.Value!;var wave=mb.Wave.Value!;var first=wave.First15Crossing.Value!;
  var price=code==EsDailyStrategyCode.MorningBear?5992.5m:code==EsDailyStrategyCode.AfternoonBullFade?6010.25m:5985m;
  var number=new EsDailyNumber(EsDailyNumericType.Decimal,"points","SyntheticControlled.UnitTest",ExactText:price.ToString(System.Globalization.CultureInfo.InvariantCulture));
  first=first with{Price=P(number)};wave=wave with{ClockId=P(code==EsDailyStrategyCode.AfternoonBullFade?"Bull.ATRmax10":"Bear.Fixed15"),Direction=P(code==EsDailyStrategyCode.AfternoonBullFade?"Up":"Down"),LockedThreshold=P(wave.LockedThreshold.Value! with{NumericType=EsDailyNumericType.Decimal,ExactText=code==EsDailyStrategyCode.AfternoonBullFade?"10":"15",BitsHex=null})};
  s=s with{Identity=s.Identity with{StrategyCode=code},Trigger=P(s.Trigger.Value! with{Price=P(number)}),MorningBull=new()};
  if(code==EsDailyStrategyCode.MorningBear)s=s with{MorningBear=P(new EsDailyMorningBearPayload{Wave=P(wave with{FirstHalfCrossing=P(first)}),SignalIndicators=P(new EsDailyIndicatorFacts{Atr14=P(new EsDailyNumber(EsDailyNumericType.Float64,"points","SyntheticControlled.UnitTest",BitsHex:BitConverter.DoubleToUInt64Bits(10d).ToString("x16")))})})};
  else if(code==EsDailyStrategyCode.AfternoonBullFade)s=s with{AfternoonBullFade=P(new EsDailyAfternoonBullFadePayload{Wave=P(wave with{FirstExtension=P(first)}),Pressure=mb.Pressure,History=mb.History})};
  else s=s with{AfternoonBearExtension=P(new EsDailyAfternoonBearExtensionPayload{Wave=P(wave with{FirstExtension=P(first)}),Pressure=mb.Pressure,History=P(mb.History.Value! with{Direction=P("Down"),ClockId=P("Bear.Fixed15")})})};
  var result=EsDailySnapshotEconomicRules.Assess(s);Assert.True(result.Candidate);Assert.Equal(code==EsDailyStrategyCode.AfternoonBullFade?1:-1,result.WaveDirection);Assert.Equal(-1,result.OrderDirection);
  if(code==EsDailyStrategyCode.AfternoonBullFade)Assert.Equal(6005.125m,result.LogicalTarget);else Assert.Null(result.LogicalTarget);
 }
}
