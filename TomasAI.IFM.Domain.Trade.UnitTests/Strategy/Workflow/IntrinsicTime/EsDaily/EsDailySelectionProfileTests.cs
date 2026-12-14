using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailySelectionProfileTests
{
    [Theory]
    [InlineData(EsDailyPolicyIds.MorningBear, "Short", RegimeDirection.Down)]
    [InlineData(EsDailyPolicyIds.Morning, "Long", RegimeDirection.Up)]
    [InlineData(EsDailyPolicyIds.BullFade, "Short", RegimeDirection.Up)]
    [InlineData(EsDailyPolicyIds.BearExtension, "Short", RegimeDirection.Down)]
    public void Published_profile_binds_exact_policy_order_side_and_frozen_DC_direction(string policy, string side, RegimeDirection direction)
    {
        var original = TradeSelectionDefaultProfiles.Create(Guid.NewGuid(), TimeFrameType.Daily);
        var hash = TradeSelectionPolicy.Hash(original);
        var bound = EsDailySelectionProfiles.Bind(original, Guid.NewGuid(), 1, policy);
        var rule = Assert.Single(bound.VariantRules, value => value.EsDailyPolicy is not null);
        Assert.Equal(policy, rule.EsDailyPolicy); Assert.Equal(side, rule.Side);
        Assert.Equal([direction], rule.AllowedRegimeDirections);
        Assert.Equal(hash, TradeSelectionPolicy.Hash(original));
        Assert.NotEqual(hash, TradeSelectionPolicy.Hash(bound));
        Assert.Throws<ArgumentException>(() => TradeSelectionPolicy.Validate(bound with { DirectionMappingVersion = "ts-direction-v1" }));
        Assert.Throws<ArgumentException>(() => TradeSelectionPolicy.ValidateRules(bound.VariantRules.Select(value => value.EsDailyPolicy is null
            ? value : value with { AllowedRegimeDirections = [direction == RegimeDirection.Up ? RegimeDirection.Down : RegimeDirection.Up] }).ToArray()));
    }

    [Fact]
    public void Unknown_policy_and_non_daily_profiles_cannot_reinterpret_legacy_rules()
    {
        var original = TradeSelectionDefaultProfiles.Create(Guid.NewGuid(), TimeFrameType.Weekly);
        Assert.Throws<ArgumentException>(() => EsDailySelectionProfiles.Bind(original, Guid.NewGuid(), 1, EsDailyPolicyIds.Morning));
        Assert.Throws<ArgumentException>(() => EsDailySelectionProfiles.Bind(original with { TargetHorizon = TimeFrameType.Daily }, Guid.NewGuid(), 1, "unknown"));
        TradeSelectionPolicy.Validate(original);
    }
}
