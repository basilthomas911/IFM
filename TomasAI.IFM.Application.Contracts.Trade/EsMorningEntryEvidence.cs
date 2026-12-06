using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared;

/// <summary>Immutable crossing evidence. New policies never reinterpret a historical daily ATR arm.</summary>
[MessagePackObject]
public sealed record EsMorningEntryEvidence
{
    public const string BullishPolicy = "ES.Morning.Bull.AtrFloor10.Dc25.PathVwap.v1";
    public const string BearishPolicy = "ES.Morning.Bear.Fixed15.Dc50.v1";
    [Key(0)] public int SchemaVersion { get; init; } = 1;
    [Key(1)] public string DetectorStreamId { get; init; } = "";
    [Key(2)] public Guid CrossingId { get; init; }
    [Key(3)] public long CrossingOrdinal { get; init; }
    [Key(4)] public long CrossingEventNs { get; init; }
    [Key(5)] public decimal CrossingPrice { get; init; }
    [Key(6)] public decimal ProjectedExtension { get; init; }
    [Key(7)] public DateTime IndicatorBarEndUtc { get; init; }
    [Key(8)] public DateTime IndicatorPublishedAtUtc { get; init; }
    [Key(9)] public decimal Ema20 { get; init; }
    [Key(10)] public decimal Ema50 { get; init; }
    [Key(11)] public decimal Ema200 { get; init; }
    [Key(12)] public decimal? RawAtr { get; init; }
    [Key(13)] public string? ModelId { get; init; }
    [Key(14)] public string? ModelSha256 { get; init; }
    [Key(15)] public double? RiskScore { get; init; }
    [Key(16)] public double? RiskCutoff { get; init; }
    [Key(17)] public double?[] Features { get; init; } = [];
    [Key(18)] public DateTime FlattenAtUtc { get; init; }
    [Key(19)] public string CalendarVersion { get; init; } = "";
}

/// <summary>Lossless post-fill monitoring checkpoint; the first exit authority is immutable.</summary>
[MessagePackObject]
public sealed record EsMorningPositionMonitoring
{
    [Key(0)] public string PolicyId { get; init; } = "";
    [Key(1)] public string DetectorStreamId { get; init; } = "";
    [Key(2)] public string ContractId { get; init; } = "";
    [Key(3)] public DateOnly SessionDate { get; init; }
    [Key(4)] public int Direction { get; init; }
    [Key(5)] public Guid FirstExecutionId { get; init; }
    [Key(6)] public long FillEventNs { get; init; }
    [Key(7)] public decimal FirstFillPrice { get; init; }
    [Key(8)] public decimal TrailDistance { get; init; }
    [Key(9)] public decimal ExtremePrice { get; init; }
    [Key(10)] public decimal StopPrice { get; init; }
    [Key(11)] public long LastOrdinal { get; init; }
    [Key(12)] public long LastEventNs { get; init; }
    [Key(13)] public Guid LastSourceId { get; init; }
    [Key(14)] public decimal LastSourcePrice { get; init; }
    [Key(15)] public string? ExitReason { get; init; }
    [Key(16)] public long? ExitOrdinal { get; init; }
    [Key(17)] public long? ExitEventNs { get; init; }
    [Key(18)] public DateTime FlattenAtUtc { get; init; }
    [Key(19)] public bool SourceVerified { get; init; }
    [Key(20)] public bool LastWasExtension { get; init; }
    [Key(21)] public int LastExtensionDirection { get; init; }
    [Key(22)] public string? LastExtensionStreamId { get; init; }
    [Key(23)] public long LastSourceSize { get; init; }
}
