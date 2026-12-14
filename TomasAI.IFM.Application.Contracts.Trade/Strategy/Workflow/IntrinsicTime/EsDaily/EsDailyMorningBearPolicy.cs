using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Frozen researched morning short. ATR is qualified at signal time, not at DC.</summary>
[MessagePackObject]
public sealed record EsDailyMorningBearPolicy(
    [property: Key(0)] decimal MinimumSignalAtr = 10m,
    [property: Key(1)] decimal TrailingDrawdownUsd = 2000m)
{
    [IgnoreMember]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsResearchedPolicy => MinimumSignalAtr == 10m && TrailingDrawdownUsd == 2000m;
}

[MessagePackObject]
public sealed record EsDailyMorningBearEntry(
    [property: Key(0)] EsDailyIndicatorEvidence SignalIndicators,
    [property: Key(1)] EsDailyMorningBearPolicy Policy);

/// <summary>Actual-fill monetary high-water mark, owned and persisted by the position actor.</summary>
[MessagePackObject]
public sealed record EsDailyCashDrawdown(
    [property: Key(0)] decimal MaximumUsd,
    [property: Key(1)] decimal OpeningCostsUsd,
    [property: Key(2)] decimal PeakMarkedPnl);
