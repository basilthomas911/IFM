using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed partial class NativeReplayFrameDispatcherTests
{
    [NativeFact]
    public async Task InitializationPublicationRequiresItsOwnPhaseAndKeepsOriginalTradeVolumeAndFrame()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        using var native = Native(clock);
        var publisher = Substitute.For<ITickAggregationEventPublisher>(); publisher.IsRunning.Returns(true);
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(), Arg.Any<ITickQuoteBufferLease>(), Arg.Any<CancellationToken>())
            .Returns(call => { call.Arg<ITickQuoteBufferLease>().Dispose(); return ValueTask.CompletedTask; });
        var live = Substitute.For<ITickLiveEventPublisher>(); var router = new TickLiveRouter(live); router.Activate("ES20261218");
        using var pool = new TickQuoteBufferPool([(1, 4)]);
        var business = false; var initialized = false;
        using var sink = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4),
            new("GLBX.MDP3", new(2026, 11, 4), 1, 42, "ES20261218", AssetTypeId.Futures), publisher, pool, router, () => business);
        var raw = Row(1).Payload; raw.Sequence = 1;
        clock.AdvanceClockTo(ReplayInputMerge.ClockInstant(raw.AvailableNs)); native.AdvanceClock(clock.GetUtcNow());
        var output = native.Apply(raw); var root = barrier.BeginFrame(generation, 1);
        using (registry.EnterRoot(root))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => sink.DispatchInitializationAsync(output.First, generation, root, () => initialized, default).AsTask());
            initialized = true;
            await sink.DispatchInitializationAsync(output.First, generation, root, () => initialized, default);
            if (output.Count > 1) await sink.DispatchInitializationAsync(output.Second, generation, root, () => initialized, default);
            await Assert.ThrowsAsync<InvalidOperationException>(() => sink.DispatchAsync(output.First, generation, root, default).AsTask());
            business = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => sink.DispatchInitializationAsync(output.First, generation, root, () => initialized, default).AsTask());
        }
        var delivered = Assert.Single(live.ReceivedCalls(), call => call.GetArguments().FirstOrDefault() is LiveTickTradeServiceEvent);
        var trade = (LiveTickTradeServiceEvent)delivered.GetArguments()[0]!;
        Assert.Equal(raw.TradeSize, trade.Trade.Size);
        Assert.Equal(raw.EventNs, trade.Trade.EventTimestampNanoseconds);
        root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, barrier.OutstandingCount);
    }
    [NativeFact]
    public async Task ReplayUsesNormalAssemblerAndRouterWithoutHoldingQuoteBuffersAcrossSourceFrames()
    {
        // Controlled source records qualify the application adapter, not a
        // historical strategy workflow or a real NATS/actor round trip.
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock);
        var publisher = Substitute.For<ITickAggregationEventPublisher>(); publisher.IsRunning.Returns(true);
        var livePublisher = Substitute.For<ITickLiveEventPublisher>(); var router = new TickLiveRouter(livePublisher);
        var pool = new TickQuoteBufferPool([(1, 4)]); router.Activate("ES20261218");
        var quotes = new List<FuturesTickQuoteData>(); var trades = new List<FuturesTickTradeData>();
        var origins = new List<MessageOrigin>();
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(), Arg.Any<ITickQuoteBufferLease>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var packet = call.Arg<FuturesTickQuoteDataChangedEvent>();
            Assert.Equal(1, packet.QuoteData.Count); quotes.Add(packet.QuoteData.Buffer[0]);
            origins.Add(MessageOrigins.Capture(packet, clock)); call.Arg<ITickQuoteBufferLease>().Dispose();
            return ValueTask.CompletedTask;
        });
        livePublisher.PublishAsync(Arg.Any<LiveTickTradeServiceEvent>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            trades.Add(call.Arg<LiveTickTradeServiceEvent>().Trade); return ValueTask.CompletedTask;
        });
        var mapping = new TickContractMapping("GLBX.MDP3", new(2026, 11, 4), 1, 42, "ES20261218", AssetTypeId.Futures);
        using var sink = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4), mapping, publisher, pool, router, () => true);
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, sink,
            new Dictionary<string, uint> { ["es"] = 1 }, (_, _, _) => ValueTask.CompletedTask);
        async Task Drive(ReplayScheduledInput<TomasAI.IFM.Application.MarketData.Rust.Replay.ReplayMarketFrame> row)
        {
            clock.AdvanceClockTo(ReplayInputMerge.ClockInstant(row.AvailabilityNs));
            await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), default);
            var root = barrier.BeginFrame(generation, row.SourceOrdinal);
            await dispatcher.DispatchInputAsync(row, root, default); root.CompleteAfterDurableEffectsRegistered();
            await dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), default);
        }
        await Drive(Row(1));
        Assert.Single(quotes); Assert.Single(trades); // No later trade or Stop was needed to flush.
        var second = Row(2); var source = second.Payload;
        source.ProviderSequence = 1; source.EventNs = Row(1).EventNs; source.TradeSize = 3;
        await Drive(second with { Payload = source, EventNs = source.EventNs });
        Assert.Equal(2, quotes.Count); Assert.Equal(2, trades.Count);
        Assert.Equal(2u, trades[0].Size); Assert.Equal(3u, trades[1].Size);
        Assert.All(origins, origin => { Assert.Equal(generation.RunId, origin.RunId); Assert.NotNull(origin.ReplayFrameId); });
        Assert.NotEqual(origins[0].ReplayFrameId, origins[1].ReplayFrameId);
        Assert.Equal(0, barrier.OutstandingCount);
        pool.Dispose();
    }

    [NativeFact]
    public async Task ReplayCannotDeliverBusinessPublicationsBeforeActivationOrWithoutAnActiveRoute()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock);
        var publisher = Substitute.For<ITickAggregationEventPublisher>(); publisher.IsRunning.Returns(true);
        var router = new TickLiveRouter(Substitute.For<ITickLiveEventPublisher>()); router.Activate("ES20261218");
        var pool = new TickQuoteBufferPool([(1, 2)]);
        var mapping = new TickContractMapping("GLBX.MDP3", new(2026, 11, 4), 1, 42, "ES20261218", AssetTypeId.Futures);
        using var sink = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4), mapping, publisher, pool, router, () => false);
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, sink,
            new Dictionary<string, uint> { ["es"] = 1 }, (_, _, _) => ValueTask.CompletedTask);
        clock.AdvanceClockTo(Start.AddSeconds(1)); var root = barrier.BeginFrame(generation, 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.DispatchInputAsync(Row(1), root, default).AsTask());
        Assert.DoesNotContain(publisher.ReceivedCalls(), c => c.GetMethodInfo().Name == "PublishAsync");
        pool.Dispose();
    }
}
