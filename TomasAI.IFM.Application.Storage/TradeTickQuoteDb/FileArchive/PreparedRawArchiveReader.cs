using System.Runtime.CompilerServices;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

/// <summary>Immutable, single-load raw read scope. Reads perform no file access, JSON encoding or content hashing.</summary>
public sealed class PreparedRawArchiveReader : ITradeTickQuoteDbReadContext, IRawArchiveQuoteReader
{
    readonly RawArchiveScope scope;
    readonly RawArchivePreparedData coverage;
    readonly RawArchiveRecord[] records;
    readonly RawArchiveRecord[] tradesByEvent;
    readonly long cutoff;
    readonly Func<string, ulong, long, bool>? admission;
    PreparedRawArchiveReader(RawArchiveScope scope, RawArchivePreparedData data, long evaluationCutoffNs)
    {
        if (string.IsNullOrWhiteSpace(scope.ContractId) || scope.SessionStartNs >= scope.SessionEndNs
            || data.CoverageStartNs < scope.SessionStartNs || data.CoverageEndNs > scope.SessionEndNs
            || data.CoverageStartNs >= data.CoverageEndNs || evaluationCutoffNs < scope.SessionStartNs)
            throw new ArgumentException("Explicit ordered session, coverage and evaluation bounds are required.");
        this.scope = scope; coverage = data; cutoff = Math.Min(evaluationCutoffNs, scope.SessionEndNs);
        records = data.Records.ToArray();
        var identities = new HashSet<(string, ulong)>();
        var persistedIds = new HashSet<long>();
        var ordinals = new Dictionary<string, ulong>(StringComparer.Ordinal);
        long previous = long.MinValue;
        foreach (var row in records)
        {
            if (string.IsNullOrWhiteSpace(row.SourceId) || row.SourceOrdinal == 0 || row.AvailableNs < previous
                || row.Trade is null && row.Quote is null || !identities.Add((row.SourceId, row.SourceOrdinal))
                || ordinals.TryGetValue(row.SourceId, out var old) && row.SourceOrdinal <= old
                || row.PersistedTickId is <= 0 || row.PersistedTickId is { } persisted && (!persistedIds.Add(persisted) || row.Trade is null))
                throw new InvalidDataException("Prepared source identity, causal order or persisted identity is invalid.");
            previous = row.AvailableNs; ordinals[row.SourceId] = row.SourceOrdinal;
            if (row.Trade is { } trade && (trade.ValueDate != scope.ValueDate || trade.Action != 'T'
                || trade.EventNanoseconds < data.CoverageStartNs || trade.EventNanoseconds >= data.CoverageEndNs
                || row.AvailableNs < Math.Max(trade.EventNanoseconds, trade.ReceiveNanoseconds) || trade.Price <= 0 || trade.Size <= 0))
                throw new InvalidDataException("Prepared trade does not match the declared original-trade scope.");
            if (row.Quote is { } quote && (quote.EventNanoseconds < data.CoverageStartNs || quote.EventNanoseconds >= data.CoverageEndNs
                || row.AvailableNs < Math.Max(quote.EventNanoseconds, quote.ReceiveNanoseconds)))
                throw new InvalidDataException("Prepared quote does not match declared coverage.");
        }
        tradesByEvent = records.Where(row => row.Trade is not null).OrderBy(row => row.Trade!.EventNanoseconds).ToArray();
    }
    PreparedRawArchiveReader(PreparedRawArchiveReader prepared, long evaluationCutoffNs, Func<string, ulong, long, bool>? recordAdmission = null)
    {
        if (evaluationCutoffNs < prepared.scope.SessionStartNs) throw new ArgumentOutOfRangeException(nameof(evaluationCutoffNs));
        scope = prepared.scope; coverage = prepared.coverage; records = prepared.records; tradesByEvent = prepared.tradesByEvent;
        cutoff = Math.Min(evaluationCutoffNs, scope.SessionEndNs);
        admission = recordAdmission ?? prepared.admission;
    }
    /// <summary>Shares the already prepared immutable source; never reloads, copies or hashes the archive.</summary>
    public PreparedRawArchiveReader WithEvaluationCutoff(long evaluationCutoffNs) => new(this, evaluationCutoffNs);
    /// <summary>Captures the replay owner's applied source head without copying, sorting or weakening nanosecond timestamps.</summary>
    public PreparedRawArchiveReader WithRecordAdmission(Func<string, ulong, long, bool> recordAdmission)
        => new(this, cutoff, recordAdmission ?? throw new ArgumentNullException(nameof(recordAdmission)));
    internal static PreparedRawArchiveReader FromPrepared(RawArchiveScope scope, RawArchivePreparedData data, long evaluationCutoffNs)
        => new(scope, data, evaluationCutoffNs);
    public static async Task<PreparedRawArchiveReader> CreateAsync(IRawArchiveLoader loader, RawArchiveScope scope,
        long evaluationCutoffNs, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(loader);
        var data = await loader.LoadAsync(scope, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return new(scope, data, evaluationCutoffNs);
    }
    public bool SupportsRawFuturesTradeStreaming => true;
    void Scope(string contract, DateOnly date)
    {
        if (!string.Equals(contract, scope.ContractId, StringComparison.Ordinal) || date != scope.ValueDate)
            throw new RawArchiveCoverageException("The requested contract/value date is not the prepared scope.");
    }
    void RequireCoverage(long from, long until, bool quotes = false)
    {
        if (!(quotes ? coverage.HasQuoteCoverage : coverage.HasTradeCoverage)
            || from < coverage.CoverageStartNs || until > coverage.CoverageEndNs)
            throw new RawArchiveCoverageException("The requested interval has no qualified raw file coverage.");
    }
    static long Nanoseconds(DateTimeOffset at) => checked((at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
    static DateTimeOffset Timestamp(long ns) => DateTimeOffset.UnixEpoch.AddTicks(ns / 100);
    void RequireWindow(TimeOnly from, TimeOnly through)
    {
        if (from > through) throw new ArgumentException("UTC window endpoints must be ordered.");
        var first = Timestamp(scope.SessionStartNs).UtcDateTime.Date;
        var last = Timestamp(scope.SessionEndNs - 1).UtcDateTime.Date;
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var start = Math.Max(scope.SessionStartNs, Nanoseconds(new DateTimeOffset(day + from.ToTimeSpan(), TimeSpan.Zero)));
            var end = Math.Min(Math.Min(scope.SessionEndNs, cutoff),
                checked(Nanoseconds(new DateTimeOffset(day + through.ToTimeSpan(), TimeSpan.Zero)) + 100));
            if (start < end) RequireCoverage(start, end);
        }
    }
    IEnumerable<RawArchiveRecord> Trades()
    {
        foreach (var row in records)
            if (Visible(row) && row.Trade is { } trade && trade.EventNanoseconds <= cutoff)
                yield return row;
    }
    bool Visible(RawArchiveRecord row) => row.AvailableNs <= cutoff
        && (admission is null || admission(row.SourceId, row.SourceOrdinal, row.AvailableNs));
    public async Task<IReadOnlyList<BootstrapTradeRow>> GetRawFuturesTradeWindowAsync(string contractId, DateOnly valueDate,
        TimeOnly fromUtc, TimeOnly throughUtc, CancellationToken token = default)
    {
        List<BootstrapTradeRow> rows = [];
        await foreach (var row in StreamRawFuturesTradeWindowAsync(contractId, valueDate, fromUtc, throughUtc, token)) rows.Add(row);
        return rows;
    }
    public async IAsyncEnumerable<BootstrapTradeRow> StreamRawFuturesTradeWindowAsync(string contractId, DateOnly valueDate,
        TimeOnly fromUtc, TimeOnly throughUtc, [EnumeratorCancellation] CancellationToken token = default)
    {
        Scope(contractId, valueDate); RequireWindow(fromUtc, throughUtc); token.ThrowIfCancellationRequested();
        foreach (var row in Trades())
        {
            token.ThrowIfCancellationRequested();
            var time = TimeOnly.FromDateTime(Timestamp(row.Trade!.EventNanoseconds).UtcDateTime);
            if (time >= fromUtc && time <= throughUtc) yield return row.Trade;
        }
        await Task.CompletedTask;
    }
    // Latest/aggregate operations read the known source prefix; bounded windows/as-of still require their requested coverage.
    void RequirePrefix() => RequireCoverage(scope.SessionStartNs, Math.Min(coverage.CoverageEndNs, cutoff));
    public Task<IReadOnlyList<BootstrapTradeRow>> GetLatestRawFuturesTradesAsync(string contractId, DateOnly throughDate, CancellationToken token = default)
    {
        Scope(contractId, throughDate); RequirePrefix(); token.ThrowIfCancellationRequested();
        List<BootstrapTradeRow> result = new(64);
        for (var index = tradesByEvent.Length - 1; index >= 0 && result.Count < 64; index--)
        {
            token.ThrowIfCancellationRequested(); var row = tradesByEvent[index];
            if (Visible(row) && row.Trade!.EventNanoseconds <= cutoff) result.Add(row.Trade);
        }
        return Task.FromResult<IReadOnlyList<BootstrapTradeRow>>(result);
    }
    RawArchiveRecord? Last(long eventCutoff)
    {
        for (var index = tradesByEvent.Length - 1; index >= 0; index--)
        {
            var row = tradesByEvent[index];
            if (Visible(row) && row.Trade!.EventNanoseconds <= eventCutoff) return row;
        }
        return null;
    }
    FuturesTickDataV2ReadModel? Tick(RawArchiveRecord? row)
    {
        if (row?.Trade is not { } trade) return null;
        if (row.PersistedTickId is not { } tickId)
            throw new NotSupportedException("Archive has no explicit persisted tick identity mapping; use original raw trade reads.");
        var model = new FuturesTickDataV2ReadModel(scope.ContractId, scope.ValueDate, tickId,
            TimeOnly.FromDateTime(Timestamp(trade.EventNanoseconds).UtcDateTime), trade.Price, checked((int)trade.Size));
        if (!model.IsValid) throw new NotSupportedException("Original tick cannot be represented by the legacy tick model without changing its validation contract.");
        return model;
    }
    public Task<FuturesTickDataV2ReadModel?> GetLastFuturesTickDataAsync(string contractId, DateOnly valueDate)
    {
        Scope(contractId, valueDate); RequirePrefix(); return Task.FromResult(Tick(Last(cutoff)));
    }
    public Task<FuturesTickDataV2ReadModel?> GetFuturesTickAtOrBeforeAsync(string contractId, DateOnly valueDate, TimeOnly tickTime, CancellationToken token = default)
    {
        Scope(contractId, valueDate); token.ThrowIfCancellationRequested();
        var day = Timestamp(scope.SessionStartNs).UtcDateTime.Date;
        var until = Nanoseconds(new DateTimeOffset(day + tickTime.ToTimeSpan(), TimeSpan.Zero));
        if (until < scope.SessionStartNs) until = checked(until + TimeSpan.TicksPerDay * 100);
        until = Math.Min(until, cutoff); RequireCoverage(scope.SessionStartNs, Math.Min(scope.SessionEndNs, checked(until + 100)));
        return Task.FromResult(Tick(Last(until)));
    }
    public Task<FuturesTickDataV2ReadModel?> GetFuturesTickDataAsync(FuturesTickDataId id)
    {
        Scope(id.ContractId, id.ValueDate); RequirePrefix();
        if (Trades().Any(row => row.PersistedTickId is null)) throw new NotSupportedException("Archive has no complete legacy persisted tick identity mapping.");
        return Task.FromResult(Tick(Trades().SingleOrDefault(row => row.PersistedTickId == id.TickId)));
    }
    public Task<FuturesTickDataId?> GetLastFuturesTickDataIdAsync(string contractId, DateOnly valueDate)
    {
        Scope(contractId, valueDate); RequirePrefix(); var row = Last(cutoff);
        if (row is not null && row.PersistedTickId is null) throw new NotSupportedException("Archive has no legacy persisted tick identity mapping.");
        return Task.FromResult(row is null ? null : new FuturesTickDataId(contractId, valueDate, row.PersistedTickId!.Value));
    }
    public Task<FuturesTickHLVDataReadModel?> GetFuturesTickHLVDataAsync(FuturesDataId id)
    {
        Scope(id.ContractId, id.ValueDate); RequireCoverage(scope.SessionStartNs, Math.Min(scope.SessionEndNs, cutoff));
        decimal high = decimal.MinValue, low = decimal.MaxValue; long volume = 0;
        foreach (var row in Trades()) { high = Math.Max(high, row.Trade!.Price); low = Math.Min(low, row.Trade.Price); volume = checked(volume + row.Trade.Size); }
        return Task.FromResult(volume == 0 ? null : new FuturesTickHLVDataReadModel(id.ContractId, id.ValueDate, high, low, volume));
    }
    public RawArchiveQuoteResult GetQuoteAtOrBefore(long eventCutoffNs, long maximumAgeNs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumAgeNs);
        if (eventCutoffNs < scope.SessionStartNs) throw new RawArchiveCoverageException("Quote cutoff precedes the prepared session.");
        var until = Math.Min(eventCutoffNs, cutoff);
        RequireCoverage(scope.SessionStartNs, Math.Min(scope.SessionEndNs, checked(until + 1)), true);
        RawArchiveQuote? best = null; long resetAt = long.MinValue;
        foreach (var row in records)
            if (row.AvailableNs <= until && Visible(row) && row.Quote is { } quote && quote.EventNanoseconds <= until)
            {
                if (quote.IsReset || !ValidQuote(quote))
                {
                    resetAt = Math.Max(resetAt, Math.Max(best?.EventNanoseconds ?? long.MinValue, quote.EventNanoseconds));
                    best = quote;
                }
                else if (quote.EventNanoseconds >= resetAt && (best is null || quote.EventNanoseconds >= best.EventNanoseconds)) best = quote;
            }
        if (best is null) return new(RawArchiveQuoteStatus.Missing, null);
        if (best.IsReset) return new(RawArchiveQuoteStatus.Reset, best);
        if (!ValidQuote(best)) return new(RawArchiveQuoteStatus.Invalid, best);
        return new(until - best.EventNanoseconds > maximumAgeNs ? RawArchiveQuoteStatus.Stale : RawArchiveQuoteStatus.Usable, best);
    }
    static bool ValidQuote(RawArchiveQuote quote) => quote.BidPrice > 0 && quote.AskPrice >= quote.BidPrice && quote.BidSize > 0 && quote.AskSize > 0;
    public Task<FuturesOptionTickDataId?> GetLastFuturesOptionTickDataIdAsync(string contractId, DateOnly valueDate) => throw new NotSupportedException("ES file scope does not provide option ticks.");
    public Task<FuturesOptionTickDataV2ReadModel?> GetFuturesOptionTickDataAsync(FuturesOptionTickDataId id) => throw new NotSupportedException("ES file scope does not provide option ticks.");
    public Task<FuturesOptionTickDataV2ReadModel?> GetLastFuturesOptionTickDataAsync(string contractId, DateOnly valueDate) => throw new NotSupportedException("ES file scope does not provide option ticks.");
}
