using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayJoinedPublicationTests
{
    static (ReplayTimeProvider Clock, ReplayCausalBarrier Barrier, ReplayCausalWorkRegistry Registry) Frame()
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); return (clock, barrier, new(clock, barrier));
    }
    static FuturesTickTradeDataChangedEvent Trade() => new()
    {
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), Subject = new(ActorType.Realtime,
            FuturesTickTradeDataChangedEvent.Actor, FuturesTickTradeDataChangedEvent.Verb, "controlled-replay-publisher-test")
    };

    [Fact]
    public async Task JoinedPublisherPreservesOriginAcrossAwaitAndStopWaitsForTheActualSend()
    {
        var f = Frame(); var supervisor = Substitute.For<IActorSupervisor>(); var producer = Substitute.For<IActorProducer>();
        supervisor.GetProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MessageOrigin? observed = null;
        producer.SendAsync<FuturesTickTradeDataChangedEvent, TickDataEntityId>(Arg.Any<ActorSubject>(), Arg.Any<FuturesTickTradeDataChangedEvent>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask(SendAsync(call.Arg<FuturesTickTradeDataChangedEvent>())));
        async Task SendAsync(FuturesTickTradeDataChangedEvent value)
        {
            entered.SetResult(); await release.Task;
            observed = MessageOrigins.Get(value); Assert.Equal(f.Clock.ReplayFrameId, observed?.ReplayFrameId);
        }
        await using var publisher = new TickAggregationEventPublisher(supervisor, timeProvider: f.Clock, replayBinding: f.Registry);
        await publisher.StartAsync();
        var root = f.Barrier.BeginFrame(f.Clock.Identity, 1); var source = Trade();
        using (f.Registry.EnterRoot(root))
        {
            var sending = publisher.PublishAsync(source).AsTask(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(sending.IsCompleted);
            var stopping = publisher.StopAsync().AsTask(); Assert.False(stopping.IsCompleted);
            release.SetResult(); await sending; await stopping;
            Assert.Equal(root.FrameId, observed?.ReplayFrameId); Assert.Equal(f.Clock.Identity.RunId, observed?.RunId);
        }
        root.CompleteAfterDurableEffectsRegistered(); Assert.False(publisher.IsRunning);
    }

    [Fact]
    public async Task JoinedPublisherRefusesUnframedPublicationAndForeignClockBeforeAnyActorSend()
    {
        var f = Frame(); var foreign = Frame(); var supervisor = Substitute.For<IActorSupervisor>();
        supervisor.GetProducer(Arg.Any<ActorMailboxId>()).Returns(Substitute.For<IActorProducer>());
        Assert.Throws<ArgumentException>(() => new TickAggregationEventPublisher(supervisor, timeProvider: f.Clock, replayBinding: foreign.Registry));
        Assert.Throws<ArgumentException>(() => new TickAggregationEventPublisher(supervisor, replayBinding: f.Registry));
        await using var publisher = new TickAggregationEventPublisher(supervisor, timeProvider: f.Clock, replayBinding: f.Registry);
        await publisher.StartAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(Trade()).AsTask());
        await supervisor.GetProducer(Arg.Any<ActorMailboxId>()).DidNotReceive()
            .SendAsync<FuturesTickTradeDataChangedEvent, TickDataEntityId>(Arg.Any<ActorSubject>(), Arg.Any<FuturesTickTradeDataChangedEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoinedLiveTickDeliveryUsesTheNormalSinkAndDoesNotReturnBeforeItsWork()
    {
        var f = Frame(); var sink = Substitute.For<ITickLiveEventSink>(); var publisher = new ReplayTickLiveEventPublisher(f.Clock, f.Registry, sink);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sink.OnTradeAsync(Arg.Any<LiveTickTradeServiceEvent>(), Arg.Any<CancellationToken>()).Returns(_ => new ValueTask(release.Task));
        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(default(LiveTickTradeServiceEvent)).AsTask());
        var root = f.Barrier.BeginFrame(f.Clock.Identity, 1);
        using (f.Registry.EnterRoot(root))
        {
            var delivery = publisher.PublishAsync(default(LiveTickTradeServiceEvent)).AsTask(); Assert.False(delivery.IsCompleted);
            release.SetResult(); await delivery;
        }
        root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, f.Barrier.OutstandingCount);
    }
}
