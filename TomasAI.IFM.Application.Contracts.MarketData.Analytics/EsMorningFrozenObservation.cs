using MessagePack;

namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared;

/// <summary>Original raw source and committed completed-bar context captured before WAL admission.</summary>
[MessagePackObject]
public sealed record EsMorningFrozenObservation
{
    [Key(0)] public Guid SourceId { get; init; }
    [Key(1)] public long EventTimestampNanoseconds { get; init; }
    [Key(2)] public long Size { get; init; }
    [Key(3)] public DateTime? EmaBarEndUtc { get; init; }
    [Key(4)] public DateTime? EmaPublishedAtUtc { get; init; }
    [Key(5)] public decimal? Ema20 { get; init; }
    [Key(6)] public decimal? Ema50 { get; init; }
    [Key(7)] public decimal? Ema200 { get; init; }
    [Key(8)] public Guid EmaObservationId { get; init; }
    [Key(9)] public string? UnavailableReason { get; init; }
    [Key(10)] public bool ContractVerified { get; init; }
    [Key(11)] public bool TradeUsable { get; init; }
}
