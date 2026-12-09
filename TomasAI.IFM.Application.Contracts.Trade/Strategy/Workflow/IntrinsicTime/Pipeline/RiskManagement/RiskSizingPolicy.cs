using MessagePack;
using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

/// <summary>Engineering defaults apply independently to exactly one triggering timeframe.</summary>
[MessagePackObject]
public sealed record RiskSizingPolicy([property: Key(0)] TimeFrameType Horizon,
    [property: Key(1)] int MaximumUnits = 10,
    [property: Key(2)] decimal PerTradeRiskFraction = .01m,
    [property: Key(3), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FuturesLossBasis = null,
    [property: Key(4), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] decimal? FuturesRoundTripCommissionUsd = null,
    [property: Key(5), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? FuturesExecutionAllowanceTicks = null)
{
    public bool HasValidFuturesLossBasis() => FuturesLossBasis is null
        ? FuturesRoundTripCommissionUsd is null && FuturesExecutionAllowanceTicks is null
        : Horizon == TimeFrameType.Daily && MaximumUnits == 1 && FuturesLossBasis == EsDailyStopRiskPolicy.Basis
            && FuturesRoundTripCommissionUsd is >= 0 and <= 2000 && FuturesExecutionAllowanceTicks is >= 0 and <= 10000;
    public static RiskSizingPolicy Default(TimeFrameType horizon)
    {
        if (horizon is not (TimeFrameType.Daily or TimeFrameType.Weekly or TimeFrameType.Monthly)) throw new ArgumentOutOfRangeException(nameof(horizon));
        return new(horizon);
    }
}
