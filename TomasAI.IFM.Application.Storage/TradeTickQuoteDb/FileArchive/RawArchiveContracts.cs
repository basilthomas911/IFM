using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;

namespace TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

/// <summary>Exact contract, exchange value date and half-open UTC session bounds.</summary>
public sealed record RawArchiveScope(string ContractId, DateOnly ValueDate, long SessionStartNs, long SessionEndNs);

/// <summary>Original best-price observation. A reset invalidates earlier book state.</summary>
public sealed record RawArchiveQuote(long EventNanoseconds, long ReceiveNanoseconds, long Sequence,
    decimal BidPrice, decimal AskPrice, long BidSize, long AskSize, bool IsReset = false);

/// <summary>File identity/ordinal is distinct from provider sequence and optional legacy persisted tick identity.</summary>
public sealed record RawArchiveRecord(string SourceId, ulong SourceOrdinal, long AvailableNs,
    BootstrapTradeRow? Trade, RawArchiveQuote? Quote, long? PersistedTickId = null);

/// <summary>One explicitly selected prepared source range. False coverage is different from verified empty data.</summary>
public sealed record RawArchivePreparedData(IReadOnlyList<RawArchiveRecord> Records,
    long CoverageStartNs, long CoverageEndNs, bool HasTradeCoverage, bool HasQuoteCoverage);

/// <summary>Decoder-neutral preparation boundary. File loading and validation occur once, before evaluation.</summary>
public interface IRawArchiveLoader
{
    Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope, CancellationToken token = default);
}

public enum RawArchiveQuoteStatus { Usable, Missing, Stale, Invalid, Reset }
public sealed record RawArchiveQuoteResult(RawArchiveQuoteStatus Status, RawArchiveQuote? Quote);

/// <summary>Small quote port without requiring the API server, PostgreSQL or legacy raw context.</summary>
public interface IRawArchiveQuoteReader
{
    RawArchiveQuoteResult GetQuoteAtOrBefore(long eventCutoffNs, long maximumAgeNs);
}

public sealed class RawArchiveCoverageException(string message) : InvalidOperationException(message);
