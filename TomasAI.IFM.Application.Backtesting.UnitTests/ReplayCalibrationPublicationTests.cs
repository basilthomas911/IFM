using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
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
    public async Task Actual_native_initialization_publication_registers_exact_sources_and_keeps_business_delayed_events()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, generation); var barrier = new ReplayCausalBarrier(generation);
        using var native = Native(clock);
        using var classifier = new ReplayCalibrationSourceAdmission(clock, barrier);
        var publisher = Substitute.For<ITickAggregationEventPublisher>(); publisher.IsRunning.Returns(true);
        var captured = new List<FuturesMarketPriceUpdatedRealtimeEvent>();
        publisher.PublishAsync(Arg.Any<FuturesMarketPriceUpdatedRealtimeEvent>(), Arg.Any<CancellationToken>())
            .Returns(call => { captured.Add(call.Arg<FuturesMarketPriceUpdatedRealtimeEvent>()); return ValueTask.CompletedTask; });
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(), Arg.Any<ITickQuoteBufferLease>(), Arg.Any<CancellationToken>())
            .Returns(call => { call.Arg<ITickQuoteBufferLease>().Dispose(); return ValueTask.CompletedTask; });
        var router = new TickLiveRouter(Substitute.For<ITickLiveEventPublisher>()); router.Activate("ES20261218");
        using var pool = new TickQuoteBufferPool([(1, 4)]);
        var raw = Row(1).Payload; raw.Sequence = 1;
        var at = ReplayInputMerge.ClockInstant(raw.AvailableNs); clock.AdvanceClockTo(at); native.AdvanceClock(at);
        var output = native.Apply(raw); native.Acknowledge(1); var start = at.AddMilliseconds(100); clock.AdvanceClockTo(start); native.AdvanceClock(start);
        using var sink = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4),
            new("GLBX.MDP3", new(2026, 11, 4), 1, 42, "ES20261218", AssetTypeId.Futures),
            publisher, pool, router, () => false, calibration: classifier, businessStart: start);
        var root = barrier.BeginFrame(generation, 1);
        using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, root.FrameId))
        {
            for (var n = 0; n < output.Count; n++)
                await sink.DispatchInitializationAsync(n == 0 ? output.First : output.Second, generation, root, () => true, default);
        }
        var source = Assert.Single(captured, value => value.VwapCheckpoint is null); var trade = source.Price.Trade!.Value;
        var command = new GenerateFuturesItiSignalCommand(source.Price.ContractId, source.Price.ValueDate,
            TimeFrameType.Daily, trade.EventTimestamp.UtcDateTime, (double)trade.LastPrice, 0)
        { SourceCursor = new(source.SourceDataset, source.Price.PublisherId, source.Price.InstrumentId,
            trade.StreamEpochId, trade.TradeOrdinal, trade.SourceSequence, trade.EventTimestamp.UtcDateTime, trade.ReceiveTimestamp.UtcDateTime) };
        using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, root.FrameId)) MessageOrigins.ForPublication(command, clock);
        Assert.True(classifier.IsCalibration(command));
        root.CompleteAfterDurableEffectsRegistered();
        var later = barrier.BeginFrame(generation, 2);
        var delayed = command with { };
        using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, later.FrameId)) MessageOrigins.ForPublication(delayed, clock);
        Assert.False(classifier.IsCalibration(delayed));
        later.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(0, barrier.OutstandingCount);
    }
}
