using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using static SnapshotAdapterFixture;
public sealed class SnapshotCompositionAdapterTests
{
 [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void FourTargetsProduceTypedCompositionInstructions(EsDailyStrategyCode code)
 {
  var s=Input(code);var selected=Selected(s);var output=new EsDailySnapshotCompositionPolicy().Assess(s,selected);Assert.True(output.Decision==EsDailyBusinessDecision.Composed,output.Explanation);
  var c=EsDailyComposedCandidateCodec.Read(output.Checks.Single(x=>x.RuleCode==EsDailyComposedCandidateCodec.CheckCode).Actual);
  Assert.Equal(code==EsDailyStrategyCode.MorningBull?1:-1,c.OrderDirection);Assert.Equal(1,c.MaximumUnits);Assert.Equal(1m,c.OneSideEstimatedCost);Assert.Equal(c,EsDailyComposedCandidateCodec.Read(EsDailyComposedCandidateCodec.Write(c)));
  Assert.Equal(code==EsDailyStrategyCode.MorningBull?6002.25m:code==EsDailyStrategyCode.MorningBear?5992.5m:code==EsDailyStrategyCode.AfternoonBullFade?6010.25m:5985m,c.BrokerLegLimitPrice);
  if(code==EsDailyStrategyCode.MorningBear){Assert.Equal(2000m,c.DrawdownUsd);Assert.Equal(40m,c.TrailDistance);Assert.Null(c.ExecutableTarget);}
  if(code==EsDailyStrategyCode.AfternoonBullFade){Assert.Equal(6005.125m,c.LogicalTarget);Assert.Equal(6005m,c.ExecutableTarget);}
  if(code==EsDailyStrategyCode.AfternoonBearExtension){Assert.Equal(-7.5m,c.ActualFillTargetOffset);Assert.Null(c.ExecutableTarget);Assert.Equal(15m,c.TrailDistance);}
  Assert.Equal(At+1_000_000_000,c.ValidUntilNs);
 }
 [Fact]public void CompositionOwnsSpreadAndDepthChecks(){var s=Input();s=s with{Market=P(s.Market.Value! with{Bid=D(Price(s.Identity.StrategyCode)-2m)})};Assert.Equal(EsDailyBusinessDecision.NotEligible,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);s=Input();s=s with{Market=P(s.Market.Value! with{AskSize=D(0)})};Assert.Equal("OC.CANDIDATE.LIQUIDITY",new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).ReasonCode);}
 [Fact]public void PreciseContractAuthorityMissingStaysUnavailable(){var s=Input();var cfg=s.Configuration.Value!;var settings=cfg.ConstructionSettings.Value!;s=s with{Configuration=P(cfg with{ConstructionSettings=P(settings with{Items=settings.Items.Where(x=>x.Name!="ContractLastTradingNs").ToImmutableArray()})})};Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);}
 [Fact]public void TextOnlyOrUnclaimedSelectionCannotCompose(){var s=Input();var selected=Selected(s);Assert.Equal(EsDailyBusinessDecision.InputUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,selected with{GroupEvidence=null}).Decision);Assert.Equal(EsDailyBusinessDecision.InputUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,selected with{CandidateAssessment=null}).Decision);}
 [Fact]public void NormalSignedDebitHelperPreservesTickCallbackOrder(){var calls=new List<decimal>();var c=CompositionSignedDebitMath.Calculate(-100.25m,-100.5m,.5m,0,price=>{calls.Add(price);return .25m;});Assert.Equal(new[]{-100.3125m,-100.5m},calls);Assert.Equal(-100.5m,c.Limit);Assert.Equal(-100.5m,CompositionSignedDebitMath.Worst(c.RawWorst,_=>.25m));}
 [Theory][InlineData(10.249999999999998d,10.25)][InlineData(10.25d,10.25)][InlineData(10.250000000000002d,10.25)][InlineData(10.2500001d,10.5)]
 public void ExistingNativeTrailEpsilonAndBinary64OrderRemainUnchanged(double threshold,double expected)=>Assert.Equal((decimal)expected,TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyCalculations.ExecutableTrailDistance(threshold));
 [Fact]public void MissingProtectionRecipeCannotBeAccepted(){var s=Input();s=s with{Extensions=s.Extensions.Remove(EsDailyProtectionConstructionRecipeCodec.ExtensionKey),MorningBull=P(s.MorningBull.Value! with{Protection=P(s.MorningBull.Value!.Protection.Value! with{CapabilityReceipt=new()})})};Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);}
 [Fact]public void DynamicAdjustmentRulesCannotSilentlyUseBaseValues(){var s=Input();var settings=s.Configuration.Value!.ConstructionSettings.Value!;s=s with{Configuration=P(s.Configuration.Value! with{ConstructionSettings=P(settings with{Items=settings.Items.Select(p=>p.Name=="CompositionAdjustmentRuleCount"?new EsDailyPolicyScalar(p.Name,N(1,"rules")):p).ToImmutableArray()})})};Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);}
}
