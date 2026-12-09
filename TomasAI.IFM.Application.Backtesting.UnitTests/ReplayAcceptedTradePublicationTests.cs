using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed partial class NativeReplayFrameDispatcherTests
{
    [NativeFact]
    public Task UnchangedPriceExecutionsRetainEveryNativeOrdinalVolumeAndSourceTimestamp()
        => QualifyAcceptedTradePublicationAsync(false);

    [NativeFact]
    public Task QuoteOnlyRowsAndAlreadyCommittedRetriesDoNotManufactureTradeExecutions()
        => QualifyAcceptedTradePublicationAsync(true);

    static async Task QualifyAcceptedTradePublicationAsync(bool quoteOnly)
    {
        // Explicit synthetic input through the actual native epoch and normal
        // managed assembler; no actor, broker, database or historical-return claim.
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation);
        var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock);
        var captured = new List<FuturesMarketPriceUpdatedRealtimeEvent>();
        var publisher = Substitute.For<ITickAggregationEventPublisher>();
        publisher.IsRunning.Returns(true);
        publisher.PublishAsync(Arg.Any<FuturesMarketPriceUpdatedRealtimeEvent>(), Arg.Any<CancellationToken>())
            .Returns(call => { captured.Add(call.Arg<FuturesMarketPriceUpdatedRealtimeEvent>()); return ValueTask.CompletedTask; });
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(), Arg.Any<ITickQuoteBufferLease>(), Arg.Any<CancellationToken>())
            .Returns(call => { call.Arg<ITickQuoteBufferLease>().Dispose(); return ValueTask.CompletedTask; });
        var router = new TickLiveRouter(Substitute.For<ITickLiveEventPublisher>());
        router.Activate("ES20261218");
        using var pool = new TickQuoteBufferPool([(1, 4)]);
        using var sink = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4),
            new("GLBX.MDP3", new(2026, 11, 4), 1, 42, "ES20261218", AssetTypeId.Futures),
            publisher, pool, router, () => true);
        for (var ordinal = 1; ordinal <= 20; ordinal++)
        {
            var raw = Row(ordinal).Payload;
            raw.Sequence = (ulong)ordinal;
            if (quoteOnly && ordinal > 1)
            {
                raw.Presence = 1; raw.Price = 0; raw.TradeSize = 0; raw.Action = raw.Side = 0;
                raw.Bid += ordinal * 250_000_000L; raw.Ask += ordinal * 250_000_000L;
            }
            clock.AdvanceClockTo(ReplayInputMerge.ClockInstant(raw.AvailableNs));
            native.AdvanceClock(clock.GetUtcNow());
            var output = native.Apply(raw);
            var root = barrier.BeginFrame(generation, ordinal);
            using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, root.FrameId))
            {
                for (var n = 0; n < output.Count; n++)
                {
                    var publication = n == 0 ? output.First : output.Second;
                    if (!quoteOnly && publication.Source.Kind == 2)
                        Assert.Equal(ordinal == 1 ? 3u : 2u, publication.Update);
                    await sink.DispatchAsync(publication, generation, root, default);
                }
            }
            root.CompleteAfterDurableEffectsRegistered();
            Assert.Equal(0, barrier.OutstandingCount);
            native.Acknowledge(raw.Sequence);
            var retry = native.Apply(raw);
            Assert.True(retry.AlreadyCommitted);
            Assert.Equal(0u, retry.Count);
        }
        var trades = captured.Where(value => value.SourceTrade is not null).ToArray();
        Assert.Equal(quoteOnly ? 1 : 20, trades.Length);
        for (var n = 0; n < trades.Length; n++)
        {
            var trade = trades[n].Price.Trade!.Value;
            Assert.Equal((long)n + 1, trade.TradeOrdinal);
            Assert.Equal(7400m, trade.LastPrice);
            Assert.Equal(2u, trade.LastSize);
            Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(Row(n + 1).EventNs / 100), trade.EventTimestamp);
        }
    }
}
