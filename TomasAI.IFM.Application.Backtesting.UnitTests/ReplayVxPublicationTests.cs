using System.Security.Cryptography;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed partial class NativeReplayFrameDispatcherTests
{
    [NativeFact]
    public async Task Vx_native_publications_use_xcbf_assembler_and_reject_a_glbx_binding()
    {
        var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(Start, identity); var barrier = new ReplayCausalBarrier(identity);
        var path = Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!;
        using var native = new NativeReplayEpoch(path, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))),
            clock.WorkerGenerationId, new(2026, 11, 4), Start, lane: 2);
        native.Register(43, 2, "VX20261118", 50_000_000, false);
        native.RegisterSource(2, [43]); native.CompleteWarmup(43);
        var publisher = Substitute.For<ITickAggregationEventPublisher>(); publisher.IsRunning.Returns(true);
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(), Arg.Any<ITickQuoteBufferLease>(), Arg.Any<CancellationToken>())
            .Returns(call => { call.Arg<ITickQuoteBufferLease>().Dispose(); return ValueTask.CompletedTask; });
        var live = Substitute.For<ITickLiveEventPublisher>(); var router = new TickLiveRouter(live);
        router.Activate("VX20261118"); router.Activate("ES20261218");
        using var pool = new TickQuoteBufferPool([(1, 4)]);
        using var sink = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4),
            new("XCBF.PITCH", new(2026, 11, 4), 2, 43, "VX20261118", AssetTypeId.Futures), publisher, pool, router, () => true);
        using var wrong = new ReplayFuturesPublicationSink(clock, barrier, new(2026, 11, 4),
            new("GLBX.MDP3", new(2026, 11, 4), 1, 43, "ES20261218", AssetTypeId.Futures), publisher, pool, router, () => true);
        var raw = Row(1).Payload;
        raw.Source = 2; raw.Instrument = 43; raw.Publisher = 2; raw.Sequence = 1;
        raw.Bid = 19_950_000_000; raw.Ask = raw.Price = 20_000_000_000;
        clock.AdvanceClockTo(Start.AddSeconds(1)); native.AdvanceClock(clock.GetUtcNow());
        var output = native.Apply(raw); var root = barrier.BeginFrame(identity, 1);
        using var origin = clock.EnterReplayFrame(identity.RunId, clock.WorkerGenerationId, root.FrameId);
        Assert.Equal(MarketDataLane.FuturesXcbf, output.First.Source.Lane);
        await Assert.ThrowsAsync<InvalidDataException>(() => wrong.DispatchAsync(output.First, identity, root, default).AsTask());
        await sink.DispatchAsync(output.First, identity, root, default);
        if (output.Count > 1) await sink.DispatchAsync(output.Second, identity, root, default);
        var delivered = Assert.Single(live.ReceivedCalls(), call => call.GetArguments().FirstOrDefault() is LiveTickTradeServiceEvent);
        var trade = (LiveTickTradeServiceEvent)delivered.GetArguments()[0]!;
        Assert.Equal(20m, trade.Trade.Price); Assert.Equal(raw.TradeSize, trade.Trade.Size);
        Assert.Equal(raw.EventNs, trade.Trade.EventTimestampNanoseconds);
        root.CompleteAfterDurableEffectsRegistered(); native.Acknowledge(1);
        Assert.Equal(0, barrier.OutstandingCount);
    }
}
