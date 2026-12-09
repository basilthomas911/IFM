using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Actual native bridge mechanics with synthetic input and a controlled
/// child-work sink. These are not actor/outbox/historical trading qualification.</summary>
public sealed partial class NativeReplayFrameDispatcherTests
{
    sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY"))) Skip = "Requires the actual native replay library."; }
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static NativeReplayEpoch Native(ReplayTimeProvider clock, Guid? generation = null)
    {
        var path = Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!;
        var native = new NativeReplayEpoch(path, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))),
            generation ?? clock.WorkerGenerationId, new(2026, 11, 4), Start);
        native.Register(42, 1, "ES20261218", 250_000_000, true);
        native.RegisterSource(1, [42]); native.CompleteWarmup(42); return native;
    }
    static ReplayScheduledInput<ReplayMarketFrame> Row(int seconds)
    {
        var ns = (Start.AddSeconds(seconds).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        var frame = new ReplayMarketFrame { Source = 1, Ordinal = (ulong)seconds, AvailableNs = ns,
            EventNs = ns - 2, ReceiveNs = ns - 1, Instrument = 42, Publisher = 1, ProviderSequence = (uint)seconds,
            Schema = 2, Presence = 3, Bid = 7_399_750_000_000, Ask = 7_400_000_000_000,
            BidSize = 5, AskSize = 7, Price = 7_400_000_000_000, TradeSize = 2, Action = (byte)'T', Side = (byte)'B' };
        return new(ns, ns - 2, ns - 1, "es", seconds, ReplayInputPriority.MarketData, frame);
    }
    static async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Rows(
        [EnumeratorCancellation] CancellationToken token = default)
    { token.ThrowIfCancellationRequested(); yield return Row(1); await Task.CompletedTask; token.ThrowIfCancellationRequested(); yield return Row(2); }
    static NativeReplayFrameDispatcher Dispatcher(ReplayTimeProvider clock, ReplayCausalBarrier barrier, NativeReplayEpoch native, Sink sink)
    {
        sink.Clock = clock;
        return new(clock, barrier, native, sink, new Dictionary<string, uint> { ["es"] = 1 },
            (time, _, token) => { token.ThrowIfCancellationRequested(); time.DispatchDueTimers(); return ValueTask.CompletedTask; });
    }
    sealed class Sink : IReplayPublicationSink
    {
        internal readonly List<LivePublication> Values = [];
        internal readonly List<MessageOrigin> Origins = [];
        internal TimeProvider? Clock;
        internal readonly TaskCompletionSource<ReplayCausalBarrier.Work> Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool HoldFirstTrade;
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation, ReplayCausalBarrier.Work frame, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Values.Add(publication);
            Origins.Add(MessageOrigins.Capture(new object(), Clock!));
            if (HoldFirstTrade && publication.Source.Kind == 2)
            { HoldFirstTrade = false; Held.SetResult(frame.RegisterChild(generation)); }
            return ValueTask.CompletedTask;
        }
    }

    sealed class TrackedSink(ReplayTimeProvider clock, ReplayCausalWorkRegistry registry) : IReplayPublicationSink
    {
        internal readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayPublicationWork> Publications = [];
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation, ReplayCausalBarrier.Work frame, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var origin = MessageOrigins.Capture(new object(), clock);
            Publications.Add(registry.PreparePublication(origin, new(ActorType.Notify, "ReplayTest", "Observed", "ES"), new string('1', 64))!);
            if (Publications.Count == 2) Ready.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    [NativeFact]
    public async Task Native_dispatcher_registers_real_publication_work_in_the_bound_registry()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        using var native = Native(clock); var sink = new TrackedSink(clock, registry);
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, sink, new Dictionary<string, uint> { ["es"] = 1 },
            (time, _, _) => { time.DispatchDueTimers(); return ValueTask.CompletedTask; }, registry);
        clock.AdvanceClockTo(Start.AddSeconds(1));
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        var root = barrier.BeginFrame(generation, 1);
        await dispatcher.DispatchInputAsync(Row(1), root, CancellationToken.None);
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(2, barrier.OutstandingCount);
        Assert.Throws<InvalidOperationException>(() => native.AdvanceClock(Start.AddSeconds(2)));
        foreach (var receipt in sink.Publications) receipt.ConfirmPublished();
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        native.AdvanceClock(Start.AddSeconds(2));
        Assert.Null(clock.ReplayFrameId);
    }

    [NativeFact]
    public void Native_dispatcher_refuses_a_foreign_registry_even_with_the_same_generation_identity()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock);
        var foreign = new ReplayCausalWorkRegistry(clock, new(generation));
        Assert.Throws<InvalidOperationException>(() => new NativeReplayFrameDispatcher(clock, barrier, native, new Sink(),
            new Dictionary<string, uint> { ["es"] = 1 }, (_, _, _) => ValueTask.CompletedTask, foreign));
    }

    [NativeFact]
    public async Task Actual_native_clock_and_next_input_wait_for_registered_child_effects()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock); var sink = new Sink { HoldFirstTrade = true };
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(generation, clock, barrier, Dispatcher(clock, barrier, native, sink), TimeSpan.FromSeconds(5));
        var running = coordinator.RunAsync(Rows(), Start.AddSeconds(3), CancellationToken.None);
        var held = await sink.Held.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(Start.AddSeconds(1), clock.GetUtcNow()); Assert.Equal(2, sink.Values.Count);
        Assert.Throws<InvalidOperationException>(() => native.AdvanceClock(Start.AddSeconds(2)));
        held.CompleteAfterDurableEffectsRegistered();
        var completed = await running.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, completed.InputFrames); Assert.Equal(4, sink.Values.Count);
        Assert.Equal(sink.Origins[0].ReplayFrameId, sink.Origins[1].ReplayFrameId);
        Assert.NotNull(sink.Origins[0].ReplayFrameId);
        Assert.NotEqual(sink.Origins[1].ReplayFrameId, sink.Origins[2].ReplayFrameId);
        Assert.Null(clock.ReplayFrameId);
        Assert.True(sink.Values[^1].TryGetVwap(out var vwap)); Assert.Equal(4m, vwap!.CumulativeVolume);
        native.AdvanceClock(Start.AddSeconds(4)); // Final input was acknowledged at end-of-range.
    }

    [NativeFact]
    public async Task Query_readers_use_exact_native_snapshots_invalidate_bad_quotes_and_retire_with_the_run()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        using var native = Native(clock); var sink = new Sink { Clock = clock };
        using var state = new ReplayMarketState(clock, barrier, new(2026, 11, 4),
            [new("ES20261218", 42, 1, MarketDataLane.FuturesGlbx)], sink);
        var reader = state.GetFuturesReader("ES20261218");
        Assert.False(reader.TryGetLastTrade(out _)); Assert.False(reader.TryGetLastQuote(out _));
        Assert.Throws<InvalidOperationException>(() => state.GetFuturesReader("NQ20261218"));
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, state,
            new Dictionary<string, uint> { ["es"] = 1 }, (_, _, _) => ValueTask.CompletedTask, registry);
        clock.AdvanceClockTo(Start.AddSeconds(1));
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        var first = barrier.BeginFrame(generation, 1);
        await dispatcher.DispatchInputAsync(Row(1), first, CancellationToken.None);
        Assert.True(reader.TryGetLastTrade(out var trade)); Assert.Equal(7400m, trade.Price); Assert.Equal(2u, trade.Size);
        Assert.True(reader.TryGetLastQuote(out var quote)); Assert.Equal(7399.75m, quote.BidPrice); Assert.Equal(7400m, quote.AskPrice);
        Assert.True(state.TryGetVwap("ES20261218", out var vwap)); Assert.Equal(2m, vwap!.CumulativeVolume);
        Assert.True(state.TryGetSessionStatistics("ES20261218", out _));
        first.CompleteAfterDurableEffectsRegistered();
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        clock.AdvanceClockTo(Start.AddSeconds(2));
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        var second = barrier.BeginFrame(generation, 2);
        using (registry.EnterRoot(second))
        {
            var corrupt = sink.Values[^1]; corrupt.Source.GenerationLow ^= 1;
            await Assert.ThrowsAsync<InvalidDataException>(() => state.DispatchAsync(corrupt, generation, second, CancellationToken.None).AsTask());
            Assert.True(reader.TryGetLastTrade(out trade)); Assert.Equal(2u, trade.Size);
        }
        var row = Row(2); var raw = row.Payload;
        raw.QuoteFlags = 4; raw.Bid = raw.Ask = 0; raw.BidSize = raw.AskSize = raw.BidCount = raw.AskCount = 0;
        await dispatcher.DispatchInputAsync(row with { Payload = raw }, second, CancellationToken.None);
        // Existing native normalization encodes undefined DBN prices as zero.
        // Preserve that contract while proving the preceding executable book
        // was replaced; execution admission must reject this zero-size book.
        Assert.True(reader.TryGetLastQuote(out quote)); Assert.Equal(0m, quote.BidPrice); Assert.Equal(0m, quote.AskPrice);
        Assert.Equal(0u, quote.BidSize); Assert.Equal(0u, quote.AskSize);
        Assert.True(state.TryGetVwap("ES20261218", out vwap)); Assert.Equal(4m, vwap!.CumulativeVolume);
        second.CompleteAfterDurableEffectsRegistered();
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        state.Dispose();
        Assert.False(reader.TryGetLastQuote(out _)); Assert.False(reader.TryGetLastTrade(out _));
        Assert.False(state.TryGetMarketPrice("ES20261218", out _)); Assert.False(state.TryGetVwap("ES20261218", out _));
        using var fresh = new ReplayMarketState(clock, barrier, new(2026, 11, 4),
            [new("ES20261218", 42, 1, MarketDataLane.FuturesGlbx)], sink);
        Assert.False(fresh.GetFuturesReader("ES20261218").TryGetLastTrade(out _));
    }

    [NativeFact]
    public async Task Native_quote_adapter_can_open_close_and_withdraw_liquidity_without_synthetic_fallbacks()
    {
        // Synthetic source frames qualify adapter mechanics only, not a real
        // historical signal, automatic strategy selection or broker transport.
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        var emulatorClock = new BacktestingEmulatorClock(clock);
        var ledger = new EmulatorLedger(emulatorClock.CreateScenario("BACKTEST", 1_000_000, 1, TimeSpan.FromSeconds(2)), emulatorClock);
        using var native = Native(clock); var sink = new Sink { Clock = clock };
        var binding = new ReplayContractBinding("ES20261218", 42, 1, MarketDataLane.FuturesGlbx);
        var quotes = new BacktestingEmulatorQuoteSink(emulatorClock, barrier, ledger, binding, new(2026, 11, 4), sink);
        Assert.Throws<InvalidOperationException>(() => new BacktestingEmulatorQuoteSink(new(clock), barrier, ledger, binding, new(2026, 11, 4), sink));
        using var state = new ReplayMarketState(clock, barrier, new(2026, 11, 4), [binding], quotes);
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, state,
            new Dictionary<string, uint> { ["es"] = 1 }, (_, _, _) => ValueTask.CompletedTask, registry);
        FrameworkOrderRequest Order(string id, bool close = false) => new("BACKTEST", id, Guid.NewGuid(), Guid.NewGuid(),
            FrameworkOrderShape.FuturesOutright, close, [new(Guid.NewGuid(), binding.ContractId, close ? -1 : 1, null, null, null, 50)],
            close ? -7401 : 7402, close ? -7401 : 7402, close ? -7401 : 7402, .25m,
            clock.GetUtcNow().UtcDateTime.AddHours(1), "controlled adapter approval", "controlled adapter reference", 1000, 1000);
        async Task Drive(ReplayScheduledInput<ReplayMarketFrame> row)
        {
            clock.AdvanceClockTo(ReplayInputMerge.ClockInstant(row.AvailabilityNs));
            await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
            var root = barrier.BeginFrame(generation, row.SourceOrdinal);
            Assert.Equal(row.SourceOrdinal, root.FrameSequence);
            await dispatcher.DispatchInputAsync(row, root, CancellationToken.None);
            root.CompleteAfterDurableEffectsRegistered();
            await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        }
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order("open")).Outcome);
        await Drive(Row(1)); Assert.Single(ledger.Snapshot().Positions);
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order("close", true)).Outcome);
        var invalid = Row(2); var raw = invalid.Payload;
        raw.QuoteFlags = 4; raw.Bid = raw.Ask = 0; raw.BidSize = raw.AskSize = raw.BidCount = raw.AskCount = 0;
        await Drive(invalid with { Payload = raw });
        Assert.False(ledger.HasFreshMarketQuotes("close")); Assert.False(ledger.SimulateOfflineFill("close", 1));
        Assert.Single(ledger.Snapshot().Positions);
        var valid = Row(3); raw = valid.Payload; raw.Bid = 7_401_250_000_000; raw.Ask = raw.Price = 7_401_500_000_000;
        await Drive(valid with { Payload = raw });
        Assert.Empty(ledger.Snapshot().Positions); Assert.Equal(1_000_060.50m, ledger.Snapshot().CashBalance);
        Assert.Equal(ledger.Snapshot().CashBalance, ledger.Snapshot().AvailableFunds);
    }

    [NativeFact]
    public async Task Physical_stall_fences_the_run_and_never_acknowledges_unfinished_native_work()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock); var sink = new Sink { HoldFirstTrade = true };
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(generation, clock, barrier, Dispatcher(clock, barrier, native, sink), TimeSpan.FromMilliseconds(150));
        await Assert.ThrowsAsync<TimeoutException>(() => coordinator.RunAsync(Rows(), Start.AddSeconds(3), CancellationToken.None));
        Assert.Equal(Start.AddSeconds(1), clock.GetUtcNow()); Assert.Equal(2, sink.Values.Count);
        Assert.Throws<InvalidOperationException>(() => native.AdvanceClock(Start.AddSeconds(2)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => barrier.WaitForQuiescenceAsync(CancellationToken.None));
    }

    [NativeFact]
    public void Foreign_native_generation_is_refused_before_any_frame_is_admitted()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        using var native = Native(clock, Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => Dispatcher(clock, new(generation), native, new()));
    }

    [NativeFact]
    public async Task Scheduled_source_facts_cannot_be_changed_before_native_admission()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock); var sink = new Sink(); var dispatcher = Dispatcher(clock, barrier, native, sink);
        clock.AdvanceClockTo(Start.AddSeconds(1));
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        var ticket = barrier.BeginFrame(generation, 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => dispatcher.DispatchInputAsync(Row(1) with { EventNs = 1 }, ticket, CancellationToken.None).AsTask());
        Assert.Empty(sink.Values);
        await dispatcher.DispatchInputAsync(Row(1), ticket, CancellationToken.None);
        ticket.CompleteAfterDurableEffectsRegistered();
        await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), CancellationToken.None);
        Assert.Equal(2, sink.Values.Count);
    }
}
