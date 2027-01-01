using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Frozen researched morning short. ATR is qualified at signal time, not at DC.</summary>
[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailyMorningBearPolicy>), 2)]
public sealed record EsDailyMorningBearPolicy(
    [property: Key(0)] decimal MinimumSignalAtr = 10m,
    [property: Key(1)] decimal TrailingDrawdownUsd = 2000m)
{
    [Key(2)]
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ExitPolicyVersion { get; init; }
    [IgnoreMember]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsResearchedPolicy => MinimumSignalAtr == 10m && (ExitPolicyVersion is null && TrailingDrawdownUsd == 2000m || ExitPolicyVersion == EsDailyExitPolicyVersions.MorningBear1750 && TrailingDrawdownUsd == 1750m);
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
