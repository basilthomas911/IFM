using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Actual native quiet-warmup mechanics with synthetic source rows.
/// This does not certify historical policy preparation or actor trading.</summary>
public sealed class ReplayInitialHistoryPrimerTests
{
    sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY"))) Skip = "Requires the actual native replay library."; }
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static readonly IReadOnlyDictionary<string, uint> Sources = new Dictionary<string, uint> { ["es"] = 1 };
    sealed class CountingSink : IReplayPublicationSink
    {
        internal int Publications;
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
            ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
        { Publications++; return ValueTask.CompletedTask; }
    }
    sealed class Fixture : IDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(Start.AddSeconds(-3), new(Guid.NewGuid(), 1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly NativeReplayEpoch Native;
        internal readonly CountingSink Sink = new();
        internal readonly ReplayMarketState Market;
        internal Fixture()
        {
            Barrier = new(Clock.Identity);
            var path = Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!;
            Native = new(path, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), Clock.WorkerGenerationId, new(2026, 11, 4), Clock.GetUtcNow());
            Native.Register(42, 1, "ES20261218", 250_000_000, true); Native.RegisterSource(1, [42]);
            Market = new(Clock, Barrier, new(2026, 11, 4), [new("ES20261218", 42, 1, MarketDataLane.FuturesGlbx)], Sink);
        }
        internal Task<ReplayInitialHistoryReceipt> Prime(params ReplayScheduledInput<ReplayMarketFrame>[] rows)
            => ReplayInitialHistoryPrimer.PrimeAsync(Native, Clock, Barrier, Market, Sources, Rows(rows), Start,
                TimeSpan.FromSeconds(5), CancellationToken.None);
        internal Task<ReplayInitialHistoryReceipt> PrimeSuffix(DateTimeOffset suffixStart,
            params ReplayScheduledInput<ReplayMarketFrame>[] rows)
            => ReplayInitialHistoryPrimer.PrimeAsync(Native, Clock, Barrier, Market, Sources, Rows(rows), Start,
                TimeSpan.FromSeconds(5), CancellationToken.None, suffixStart);
        public void Dispose() { Market.Dispose(); Native.Dispose(); }
    }
    static ReplayScheduledInput<ReplayMarketFrame> Row(int seconds, long ordinal, long price)
    {
        var ns = (Start.AddSeconds(seconds).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        return new(ns, ns, ns, "es", ordinal, ReplayInputPriority.MarketData,
            new ReplayMarketFrame { Source = 1, Ordinal = (ulong)ordinal, AvailableNs = ns, EventNs = ns, ReceiveNs = ns,
                Instrument = 42, Publisher = 1, ProviderSequence = (uint)ordinal, Schema = 2, Presence = 3,
                Bid = price, Ask = price + 250_000_000, BidSize = 10, AskSize = 10, Price = price, TradeSize = 1, Action = (byte)'T' });
    }
    static async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Rows(ReplayScheduledInput<ReplayMarketFrame>[] rows,
        [EnumeratorCancellation] CancellationToken token = default)
    { foreach (var row in rows) { token.ThrowIfCancellationRequested(); yield return row; } await Task.CompletedTask; }

    [NativeFact]
    public async Task Explicit_suffix_preserves_every_trade_after_the_completed_seed_boundary_once()
    {
        using var f = new Fixture();
        var receipt = await f.PrimeSuffix(Start.AddSeconds(-2),
            Row(-3, 1, 7_400_000_000_000), Row(-2, 2, 7_400_250_000_000), Row(-1, 3, 7_400_500_000_000));
        Assert.Equal(3ul, receipt.NativeInputs);
        Assert.Equal(Start.AddSeconds(-2), receipt.InitializationSeedCutoffUtc);
        Assert.Equal(0, f.Sink.Publications);
        var trades = receipt.InitializationView(f.Native, f.Clock).Where(value => value.Update == 3).ToArray();
        Assert.Equal(2, trades.Length);
        Assert.True(f.Market.TryGetVwap("ES20261218", out var vwap));
        Assert.Equal(3m, vwap!.CumulativeVolume);
        Assert.Equal(22200.75m, vwap.CumulativePriceVolume);
        Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    [NativeFact]
    public async Task Explicit_suffix_rejects_quote_only_history_instead_of_promoting_a_stale_trade()
    {
        using var f = new Fixture();
        var quote = Row(-1, 2, 7_400_500_000_000); var raw = quote.Payload;
        raw.Presence = 1; raw.Price = 0; raw.TradeSize = 0; raw.Action = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => f.PrimeSuffix(Start.AddSeconds(-1),
            Row(-2, 1, 7_400_000_000_000), quote with { Payload = raw }));
        Assert.Equal(0, f.Sink.Publications);
        Assert.Throws<InvalidOperationException>(() => f.Barrier.BeginFrame(f.Clock.Identity, 1));
    }

    [NativeFact]
    public async Task Explicit_suffix_cannot_reclassify_unbounded_or_future_history_as_initialization()
    {
        foreach (var boundary in new[] { Start.AddSeconds(-3), Start, Start.AddSeconds(1) })
        {
            using var f = new Fixture();
            await Assert.ThrowsAsync<ArgumentException>(() => f.PrimeSuffix(boundary, Row(-1, 1, 7_400_000_000_000)));
            Assert.Equal(0, f.Sink.Publications);
        }
    }

    [NativeFact]
    public async Task QuietHistoryPrimesRealNativeStateAndHandsOffWithoutRepeatingExecutions()
    {
        using var f = new Fixture();
        var receipt = await f.Prime(Row(-2, 1, 7_400_000_000_000), Row(-1, 2, 7_400_250_000_000));
        Assert.Equal(2ul, receipt.NativeInputs); Assert.Equal(Start, f.Clock.GetUtcNow());
        Assert.True(receipt.InitialPublicationCount > 0);
        Assert.Equal(Start.AddSeconds(-1).AddTicks(-1), receipt.InitializationSeedCutoffUtc);
        Assert.Equal(0, f.Sink.Publications); Assert.Equal(0, f.Barrier.OutstandingCount);
        Assert.True(f.Market.TryGetSessionStatistics("ES20261218", out var session)); Assert.Equal(2m, session.Volume);
        Assert.True(f.Market.TryGetVwap("ES20261218", out var initial)); Assert.Equal(14800.25m, initial!.CumulativePriceVolume);
        var registry = new ReplayCausalWorkRegistry(f.Clock, f.Barrier); registry.RequireFrames();
        var dispatcher = new NativeReplayFrameDispatcher(f.Clock, f.Barrier, f.Native, f.Market, Sources,
            (time, _, _) => { time.DispatchDueTimers(); return ValueTask.CompletedTask; }, registry, receipt);
        Assert.Throws<InvalidOperationException>(() => new NativeReplayFrameDispatcher(f.Clock, f.Barrier, f.Native, f.Market, Sources,
            (_, _, _) => ValueTask.CompletedTask, registry, receipt));
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(f.Clock.Identity, f.Clock, f.Barrier, dispatcher, TimeSpan.FromSeconds(5));
        var result = await coordinator.RunAsync(Rows([Row(1, 3, 7_400_500_000_000)]), Start.AddSeconds(2), CancellationToken.None);
        Assert.Equal(1, result.InputFrames); Assert.Equal(2, f.Sink.Publications);
        Assert.True(f.Market.TryGetVwap("ES20261218", out var final));
        Assert.Equal(3m, final!.CumulativeVolume); Assert.Equal(22200.75m, final.CumulativePriceVolume);
    }

    [NativeFact]
    public async Task A_foreign_handoff_does_not_consume_the_valid_receipt()
    {
        using var f = new Fixture(); var receipt = await f.Prime(Row(-1, 1, 7_400_000_000_000));
        Assert.Throws<InvalidOperationException>(() => new NativeReplayFrameDispatcher(f.Clock, f.Barrier, f.Native, new CountingSink(), Sources,
            (_, _, _) => ValueTask.CompletedTask, initialHistory: receipt));
        _ = new NativeReplayFrameDispatcher(f.Clock, f.Barrier, f.Native, f.Market, Sources,
            (_, _, _) => ValueTask.CompletedTask, initialHistory: receipt);
    }

    [NativeFact]
    public async Task A_quote_only_tail_preserves_the_last_genuine_trade_without_counting_it_twice()
    {
        using var f = new Fixture();
        var quote = Row(-1, 2, 7_400_500_000_000); var raw = quote.Payload;
        raw.Presence = 1; raw.Price = 0; raw.TradeSize = 0; raw.Action = 0;
        var receipt = await f.Prime(Row(-2, 1, 7_400_000_000_000), quote with { Payload = raw });
        Assert.Equal(2ul, receipt.NativeInputs); Assert.Equal(0, f.Sink.Publications);
        Assert.Equal(Start.AddSeconds(-2).AddTicks(-1), receipt.InitializationSeedCutoffUtc);
        Assert.True(f.Market.TryGetMarketPrice("ES20261218", out var current));
        Assert.Equal(7400m, current.Trade?.LastPrice); Assert.Equal(7400.50m, current.Quote?.BidPrice);
        Assert.True(f.Market.TryGetVwap("ES20261218", out var vwap));
        Assert.Equal(1m, vwap!.CumulativeVolume); Assert.Equal(7400m, vwap.CumulativePriceVolume);
    }

    [NativeFact]
    public async Task A_withdrawn_final_book_is_never_replaced_by_the_earlier_valid_quote_during_priming()
    {
        using var f = new Fixture();
        var quote = Row(-1, 2, 7_400_500_000_000); var raw = quote.Payload;
        raw.Presence = 1; raw.Price = 0; raw.TradeSize = 0; raw.Action = 0;
        raw.Bid = raw.Ask = 0; raw.BidSize = raw.AskSize = 0; raw.QuoteFlags = 4;
        await f.Prime(Row(-2, 1, 7_400_000_000_000), quote with { Payload = raw });
        Assert.True(f.Market.TryGetMarketPrice("ES20261218", out var current));
        Assert.Equal(7400m, current.Trade?.LastPrice); Assert.Equal(0m, current.Quote?.BidPrice);
        Assert.Equal(0u, current.Quote?.BidSize); Assert.Equal(0, f.Sink.Publications);
    }

    [NativeFact]
    public async Task Empty_or_business_interval_history_fails_closed_without_forwarding()
    {
        foreach (var rows in new[] { Array.Empty<ReplayScheduledInput<ReplayMarketFrame>>(), new[] { Row(0, 1, 7_400_000_000_000) } })
        {
            using var f = new Fixture(); await Assert.ThrowsAsync<InvalidDataException>(() => f.Prime(rows));
            Assert.Equal(0, f.Sink.Publications); Assert.False(f.Market.TryGetMarketPrice("ES20261218", out _));
            Assert.Throws<InvalidOperationException>(() => f.Barrier.BeginFrame(f.Clock.Identity, 1));
        }
    }

    [NativeFact]
    public async Task Timers_or_existing_business_state_cannot_be_reclassified_as_initial_history()
    {
        using var f = new Fixture(); using var timer = f.Clock.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Prime(Row(-1, 1, 7_400_000_000_000)));
        Assert.Equal(0, f.Sink.Publications);
    }
}
