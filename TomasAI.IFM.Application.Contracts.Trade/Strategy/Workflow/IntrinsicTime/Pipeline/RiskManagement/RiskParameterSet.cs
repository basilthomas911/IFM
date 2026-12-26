using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

/// <summary>Published engineering policy. Emulator figures are explicit configuration, never broker margin quotations.</summary>
public sealed record RiskParameterSet
{
    [JsonRequired] public short SchemaVersion { get; init; } = 1;
    [JsonRequired] public Guid ParameterSetId { get; init; }
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public TimeFrameType TargetHorizon { get; init; }
    [JsonRequired] public string Root { get; init; } = "ES";
    [JsonRequired] public string Currency { get; init; } = "USD";
    [JsonRequired] public string Environment { get; init; } = "Emulator";
    [JsonRequired] public int MaximumUnits { get; init; } = 10;
    [JsonRequired] public decimal PerTradeRiskFraction { get; init; } = .01m;
    [JsonRequired] public string RiskCapitalBasis { get; init; } = "AvailableSettledCash";
    [JsonRequired] public int MarginMethodVersion { get; init; } = 1;
    [JsonRequired] public decimal MarginPerGrossContract { get; init; } = 25000m;
    [JsonRequired] public decimal FeePerGrossContract { get; init; } = 5m;
    [JsonRequired] public decimal VariationReservePerGrossContract { get; init; } = 1000m;
    [JsonRequired] public decimal IncrementalLossReserve { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FuturesLossBasis { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal? FuturesRoundTripCommissionUsd { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? FuturesExecutionAllowanceTicks { get; init; }

    static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new TradeSelectionPolicy.CanonicalDecimalConverter() }
    };

    public RiskSizingPolicy Sizing() => new(TargetHorizon, MaximumUnits, PerTradeRiskFraction,
        FuturesLossBasis, FuturesRoundTripCommissionUsd, FuturesExecutionAllowanceTicks);
    public string Serialize() { EsDaily.Snapshots.Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("RiskParameterSet.Serialize"); Validate(); return JsonSerializer.Serialize(this, Options); }
    public string Hash() { EsDaily.Snapshots.Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("RiskParameterSet.Hash");return TradeSelectionPolicy.HashJson(Serialize()); }
    public static RiskParameterSet Read(string json)
    {
        EsDaily.Snapshots.Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("RiskParameterSet.Read");
        TradeSelectionPolicy.CheckJson(json);
        var value = JsonSerializer.Deserialize<RiskParameterSet>(json, Options) ?? throw new ArgumentException("RM.CONFIG.MISSING",nameof(json));
        value.Validate(); return value;
    }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0015", Justification = "This parameterless model validation reports malformed persisted instance content, not a caller argument.")]
    public void Validate()
    {
        if (SchemaVersion is not (1 or 2) || ParameterSetId == Guid.Empty || Version <= 0
            || TargetHorizon is not (TimeFrameType.Daily or TimeFrameType.Weekly or TimeFrameType.Monthly)
            || !string.Equals(Root,"ES",StringComparison.Ordinal) || !string.Equals(Currency,"USD",StringComparison.Ordinal) || !string.Equals(Environment,"Emulator",StringComparison.Ordinal) || !string.Equals(RiskCapitalBasis,"AvailableSettledCash",StringComparison.Ordinal)
            || MaximumUnits is <= 0 or > 100 || PerTradeRiskFraction is <= 0 or > 1 || MarginMethodVersion != 1
            || MarginPerGrossContract is <= 0 or > 1000000 || FeePerGrossContract is < 0 or > 1000
            || VariationReservePerGrossContract is < 0 or > 1000000 || IncrementalLossReserve is < 0 or > 1000000)
            throw new ArgumentException("RM.CONFIG.INVALID");
        if (SchemaVersion == 1
            ? FuturesLossBasis is not null || FuturesRoundTripCommissionUsd is not null || FuturesExecutionAllowanceTicks is not null
            : Version < 2 || TargetHorizon != TimeFrameType.Daily || MaximumUnits != 1
                || FuturesLossBasis != EsDailyStopRiskPolicy.Basis || FuturesRoundTripCommissionUsd is null
                || FuturesExecutionAllowanceTicks is null || FuturesRoundTripCommissionUsd < FeePerGrossContract
                || FuturesRoundTripCommissionUsd is < 0 or > 2000 || FuturesExecutionAllowanceTicks is < 0 or > 10000)
            throw new ArgumentException("RM.CONFIG.ES_DAILY_STOP_RISK_INVALID");
    }
    /// <summary>Three stable draft identities, one per horizon. Creation does not publish, assign or activate them.</summary>
    public static RiskParameterSet Default(TimeFrameType horizon) => new()
    {
        TargetHorizon = horizon,
        ParameterSetId = horizon switch
        {
            TimeFrameType.Daily => Guid.Parse("597ecfc1-23b3-4fb2-8ed4-49172cb58f01"),
            TimeFrameType.Weekly => Guid.Parse("597ecfc1-23b3-4fb2-8ed4-49172cb58f02"),
            TimeFrameType.Monthly => Guid.Parse("597ecfc1-23b3-4fb2-8ed4-49172cb58f03"),
            _ => throw new ArgumentOutOfRangeException(nameof(horizon))
        }
    };
}
