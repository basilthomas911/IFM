using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using static SnapshotAdapterFixture;
public sealed class CompositionConstraintParityTests
{
 static EsDailyStrategySnapshot Set(EsDailyStrategySnapshot s,string name,EsDailyField<EsDailyNumber> value){var cfg=s.Configuration.Value!;var list=cfg.ConstructionSettings.Value!;return s with{Configuration=P(cfg with{ConstructionSettings=P(list with{Items=list.Items.Select(p=>p.Name==name?new EsDailyPolicyScalar(name,value):p).ToImmutableArray()})})};}
 [Theory][InlineData("0.0999999999999999999999999999",false)][InlineData("0.1",true)][InlineData("0.1000000000000000000000000001",true)]
 public void ExactOuterToleranceBoundaryMatchesNormalResolver(string bound,bool allowed)
 {
  var value=decimal.Parse(bound,CultureInfo.InvariantCulture);var s=Set(Set(Set(Input(),"BalanceTolerance",D(.1m)),"VariantBalanceTolerance",D(.1m)),"MaximumDeltaTolerance",D(value));
  Assert.Equal(allowed,CompositionConfigurationMath.ResolvedDeltaAllowed(.1m,value,.1m,1m,"Bullish"));
  Assert.Equal(allowed,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision==EsDailyBusinessDecision.Composed);
 }
 [Fact]public void VariantToleranceAndMaximumLegsCannotBeRelaxed(){var s=Set(Set(Set(Input(),"BalanceTolerance",D(.1m)),"MaximumDeltaTolerance",D(.1m)),"VariantBalanceTolerance",D(.05m));Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);s=Set(Input(),"MaximumLegs",N(0,"legs"));Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);}
 [Fact]public void BaseConfigurationIdentityAndSymmetryConstraintsRemainNormal(){Assert.True(CompositionConfigurationMath.BaseAllowed(1,1,.1m,.1m,.1m,false,false));Assert.False(CompositionConfigurationMath.BaseAllowed(1,-1,.1m,.1m,.1m,false,false));Assert.False(CompositionConfigurationMath.BaseAllowed(1,1,.1m,.1m,.1m,true,false));Assert.True(CompositionConfigurationMath.LegCountAllowed(1,1));Assert.False(CompositionConfigurationMath.LegCountAllowed(1,0));}
}
