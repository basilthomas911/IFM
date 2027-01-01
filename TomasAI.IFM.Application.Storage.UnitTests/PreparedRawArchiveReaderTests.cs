using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using Xunit;

namespace TomasAI.IFM.Application.Storage.UnitTests;

public sealed class PreparedRawArchiveReaderTests
{
    static readonly DateOnly Date = new(2026, 11, 9);
    static readonly long Start = new DateTimeOffset(2026, 11, 8, 23, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000;
    const long Second = 1_000_000_000;
    static readonly RawArchiveScope Scope = new("ES20261218", Date, Start, Start + 23 * 3600 * Second);
    static RawArchiveRecord Trade(ulong ordinal, long seconds, decimal price = 7400, long? tickId = null, long? availableSeconds = null)
        => new("file1", ordinal, Start + (availableSeconds ?? seconds) * Second + 5,
            new(Date, price, 2, 42, Start + seconds * Second, Start + seconds * Second + 5, (short)'T', 0, 123, 1), null, tickId);
    static RawArchiveRecord Quote(ulong ordinal, long seconds, bool reset = false, long? available = null)
        => new("file1", ordinal, Start + (available ?? seconds) * Second + 5, null,
            new(Start + seconds * Second, Start + seconds * Second + 5, 42, 7400, 7400.25m, 4, 6, reset));
    sealed class Loader(RawArchivePreparedData data) : IRawArchiveLoader
    {
        public int Loads;
        public Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope, CancellationToken token = default)
        { token.ThrowIfCancellationRequested(); Loads++; return Task.FromResult(data); }
    }
    static Loader Source(IReadOnlyList<RawArchiveRecord> rows, bool trades = true, bool quotes = true)
        => new(new(rows, Scope.SessionStartNs, Scope.SessionEndNs, trades, quotes));
    static Task<PreparedRawArchiveReader> Reader(Loader loader, long seconds = 100)
        => PreparedRawArchiveReader.CreateAsync(loader, Scope, Start + seconds * Second);

    [Fact]
    public async Task Prepared_copy_and_advancing_cutoff_reuse_one_load_without_lookahead()
    {
        var rows = new[] { Trade(1, 10), Trade(2, 11, 7401, availableSeconds: 90) };
        var loader = Source(rows); var reader = await Reader(loader, 20);
        rows[0] = Trade(1, 10, 9999); // Caller mutation cannot change prepared records.
        var first = await reader.GetRawFuturesTradeWindowAsync(Scope.ContractId, Date, new(23, 0), new(23, 59));
        Assert.Single(first); Assert.Equal(7400, first[0].Price);
        Assert.Equal(2, (await reader.WithEvaluationCutoff(Start + 95 * Second).GetRawFuturesTradeWindowAsync(Scope.ContractId, Date, new(23, 0), new(23, 59))).Count);
        Assert.Equal(1, loader.Loads);
    }
    [Fact]
    public async Task Distinct_identical_trades_are_preserved_with_original_sequence()
    {
        var reader = await Reader(Source([Trade(1, 10), Trade(2, 10)]));
        var rows = await reader.GetRawFuturesTradeWindowAsync(Scope.ContractId, Date, new(23, 0), new(23, 59));
        Assert.Equal(2, rows.Count); Assert.All(rows, row => Assert.Equal(42, row.Sequence));
    }
    [Fact]
    public async Task Latest64_uses_event_time_not_late_arrival_order()
    {
        var rows = Enumerable.Range(1, 70).Select(i => Trade((ulong)i, i, 7400 + i)).ToList();
        rows.Add(Trade(71, 1, 7000, availableSeconds: 90));
        var reader = await Reader(Source(rows));
        var latest = await reader.GetLatestRawFuturesTradesAsync(Scope.ContractId, Date);
        Assert.Equal(64, latest.Count); Assert.Equal(7470, latest[0].Price); Assert.Equal(7407, latest[^1].Price);
    }
    [Fact]
    public async Task As_of_and_aggregate_respect_session_and_cutoff()
    {
        var reader = await Reader(Source([Trade(1, 10, 7400, tickId: 101), Trade(2, 3601, 7410, tickId: 102), Trade(3, 3610, 7420, tickId: 103)]), 3605);
        var tick = await reader.GetFuturesTickAtOrBeforeAsync(Scope.ContractId, Date, new(0, 0, 3));
        Assert.Equal(7410, tick!.Price); Assert.Equal(new TimeOnly(0, 0, 1), tick.TickTime); Assert.Equal(102, tick.TickId); Assert.True(tick.IsValid);
        Assert.True((await reader.GetLastFuturesTickDataAsync(Scope.ContractId, Date))!.IsValid);
        var hlv = await reader.GetFuturesTickHLVDataAsync(new FuturesDataId(Scope.ContractId, Date));
        Assert.Equal(7410, hlv!.HighPrice); Assert.Equal(7400, hlv.LowPrice); Assert.Equal(4, hlv.Volume);
    }
    [Fact]
    public async Task Missing_coverage_throws_but_verified_empty_returns_empty()
    {
        var empty = await Reader(Source([]));
        Assert.Empty(await empty.GetLatestRawFuturesTradesAsync(Scope.ContractId, Date));
        Assert.Null(await empty.GetLastFuturesTickDataAsync(Scope.ContractId, Date));
        Assert.Null(await empty.GetLastFuturesTickDataIdAsync(Scope.ContractId, Date));
        var missing = await Reader(Source([], trades: false));
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => missing.GetLatestRawFuturesTradesAsync(Scope.ContractId, Date));
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => empty.GetLastFuturesTickDataAsync("ES_OTHER", Date));
    }
    [Fact]
    public async Task Identity_reads_require_explicit_mapping_and_never_use_provider_sequence()
    {
        var reader = await Reader(Source([Trade(1, 10)]));
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.GetFuturesTickDataAsync(new(Scope.ContractId, Date, 42)));
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.GetLastFuturesTickDataIdAsync(Scope.ContractId, Date));
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.GetLastFuturesTickDataAsync(Scope.ContractId, Date));
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.GetFuturesTickAtOrBeforeAsync(Scope.ContractId, Date, new(23, 0, 15)));
        Assert.Single(await reader.GetLatestRawFuturesTradesAsync(Scope.ContractId, Date));
        var mapped = await Reader(Source([Trade(1, 10, tickId: 1001)]));
        Assert.Equal(1001, (await mapped.GetLastFuturesTickDataIdAsync(Scope.ContractId, Date))!.TickId);
        var model = await mapped.GetFuturesTickDataAsync(new(Scope.ContractId, Date, 1001));
        Assert.Equal(7400, model!.Price); Assert.True(model.IsValid);
        Assert.Null(await mapped.GetFuturesTickDataAsync(new(Scope.ContractId, Date, 42)));
    }
    [Fact]
    public async Task Quotes_obey_earlier_asof_availability_and_age()
    {
        var reader = await Reader(Source([Quote(1, 10), Quote(2, 11, available: 90)]));
        Assert.Equal(10 * Second + Start, reader.GetQuoteAtOrBefore(Start + 20 * Second, 20 * Second).Quote!.EventNanoseconds);
        Assert.Equal(RawArchiveQuoteStatus.Stale, reader.GetQuoteAtOrBefore(Start + 30 * Second, Second).Status);
    }
    [Fact]
    public async Task Reset_is_not_resurrected_by_a_late_older_quote()
    {
        var reader = await Reader(Source([Quote(1, 10), Quote(2, 20, reset: true), Quote(3, 15, available: 30)]));
        Assert.Equal(RawArchiveQuoteStatus.Reset, reader.GetQuoteAtOrBefore(Start + 40 * Second, 100 * Second).Status);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Late_invalidation_supersedes_newer_event_and_blocks_older_recovery(bool reset)
    {
        var invalidation = Quote(2, 10, reset: reset, available: 30);
        if (!reset) invalidation = invalidation with { Quote = invalidation.Quote! with { BidSize = 0 } };
        var reader = await Reader(Source([Quote(1, 20), invalidation, Quote(3, 15, available: 40), Quote(4, 25, available: 50)]));
        Assert.Equal(reset ? RawArchiveQuoteStatus.Reset : RawArchiveQuoteStatus.Invalid,
            reader.GetQuoteAtOrBefore(Start + 45 * Second, 100 * Second).Status);
        Assert.Equal(RawArchiveQuoteStatus.Usable, reader.GetQuoteAtOrBefore(Start + 55 * Second, 100 * Second).Status);
    }
    [Fact]
    public async Task Quote_status_distinguishes_missing_invalid_and_absent_coverage()
    {
        var empty = await Reader(Source([]));
        Assert.Equal(RawArchiveQuoteStatus.Missing, empty.GetQuoteAtOrBefore(Start + 20 * Second, Second).Status);
        var row = Quote(1, 10); var invalid = await Reader(Source([row with { Quote = row.Quote! with { BidSize = 0 } }]));
        Assert.Equal(RawArchiveQuoteStatus.Invalid, invalid.GetQuoteAtOrBefore(Start + 20 * Second, 100 * Second).Status);
        var missing = await Reader(Source([], quotes: false));
        Assert.Throws<RawArchiveCoverageException>(() => missing.GetQuoteAtOrBefore(Start + Second, Second));
    }
    [Fact]
    public async Task Source_ordinal_collision_fails_without_dropping_data()
        => await Assert.ThrowsAsync<InvalidDataException>(() => Reader(Source([Trade(1, 10), Trade(1, 11)])));
    [Fact]
    public async Task Invalid_availability_or_duplicate_legacy_mapping_fails_during_preparation()
    {
        var trade = Trade(1, 10);
        await Assert.ThrowsAsync<InvalidDataException>(() => Reader(Source([trade with { AvailableNs = trade.Trade!.EventNanoseconds - 1 }])));
        await Assert.ThrowsAsync<InvalidDataException>(() => Reader(Source([Trade(1, 10, tickId: 4), Trade(2, 11, tickId: 4)])));
    }
    [Fact]
    public async Task Subrange_coverage_rejects_uncovered_prefix_but_allows_qualified_window()
    {
        var loader = new Loader(new([Trade(1, 10)], Start + 5 * Second, Scope.SessionEndNs, true, true));
        var reader = await Reader(loader);
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => reader.GetLastFuturesTickDataAsync(Scope.ContractId, Date));
        Assert.Single(await reader.GetRawFuturesTradeWindowAsync(Scope.ContractId, Date, new(23, 0, 5), new(23, 0, 15)));
        Assert.Throws<RawArchiveCoverageException>(() => reader.GetQuoteAtOrBefore(Start - Second, Second));
    }
    [Fact]
    public async Task Options_are_explicitly_unsupported_and_cancellation_is_observed()
    {
        var reader = await Reader(Source([Trade(1, 10)]));
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.GetLastFuturesOptionTickDataAsync("OPTION", Date));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.GetRawFuturesTradeWindowAsync(Scope.ContractId, Date, new(23, 0), new(23, 59), cancel.Token));
    }
}
