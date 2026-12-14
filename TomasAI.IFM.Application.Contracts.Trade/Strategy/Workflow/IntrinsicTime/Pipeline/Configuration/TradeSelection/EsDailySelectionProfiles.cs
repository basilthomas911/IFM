using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;

/// <summary>Creates a separately published, explicitly bound profile; never edits a historical policy.</summary>
public static class EsDailySelectionProfiles
{
    public static TradeSelectionParameterSet Bind(TradeSelectionParameterSet source, Guid id, int version, string policy)
    {
        if (source.TargetHorizon != TimeFrameType.Daily || source.InstrumentRoot != "ES" || id == Guid.Empty || version <= 0)
            throw new ArgumentException("ES_DAILY.SELECTION_SCOPE_INVALID");
        var side = policy switch
        {
            "ES.Daily.MorningBull.GuardedEntry.v1" => "Long",
            "ES.Daily.MorningBear.ATR10.Drawdown2000.v1" or "ES.Daily.AfternoonBull.ExtensionFade.v1" or "ES.Daily.AfternoonBear.ExtensionShort.v1" => "Short",
            _ => throw new ArgumentException("ES_DAILY.SELECTION_POLICY_UNKNOWN")
        };
        var direction = policy is "ES.Daily.AfternoonBear.ExtensionShort.v1" or "ES.Daily.MorningBear.ATR10.Drawdown2000.v1" ? RegimeDirection.Down : RegimeDirection.Up;
        var bound = source with
        {
            ParameterSetId = id, Version = version, ProfileCode = policy, DirectionMappingVersion = "ts-direction-es-daily-v1",
            VariantRules = source.VariantRules.Select(rule => rule.BuilderCapabilityCode == "Future" && rule.Side == side
                ? rule with { EsDailyPolicy = policy, AllowedRegimeDirections = [direction] }
                : rule with { EsDailyPolicy = null }).ToArray()
        };
        TradeSelectionPolicy.Validate(bound);
        return bound;
    }
}
