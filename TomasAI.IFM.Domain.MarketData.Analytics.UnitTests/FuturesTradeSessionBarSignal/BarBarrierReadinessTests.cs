using NSubstitute;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesTradeSessionBarSignal;

public sealed class BarBarrierReadinessTests
{
    [Fact]
    public async Task Startup_unready_tick_does_not_kill_final_session_bar_publication()
    {
        var date = new DateOnly(2026, 11, 30);
        var calendar = new CmeFuturesMarketSessionCalendar();
        var close = calendar.GetSession(date).EndUtc;
        var clock = new BarrierClock(close.AddMilliseconds(-100));
        var handler = new RealtimeMailboxSafetyFixture.Handler();
        var series = MarketSeriesIdentity.ForContract("ES20261218");
        handler.Context.Accumulators.Returns(new FuturesTradeSessionBarAccumulatorRegistry(calendar,
            new PrefixFuturesTradeSessionBarSeriesResolver(new Dictionary<string, MarketSeriesIdentity> { ["ES"] = series }), clock));
        handler.Context.TimeProvider.Returns(clock);
        int ready = 0, reads = 0;
        handler.Context.IsReady.Returns(_ => { Interlocked.Increment(ref reads); return Volatile.Read(ref ready) != 0; });
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Context.SendAsync<FuturesTradeSessionBarSignalBarrierRealtimeEvent, FuturesTradeSessionBarAccumulatorEntityId>(
                Arg.Any<FuturesTradeSessionBarSignalBarrierRealtimeEvent>())
            .Returns(call => new ValueTask(PublishBarrier(call.Arg<FuturesTradeSessionBarSignalBarrierRealtimeEvent>())));
        async Task PublishBarrier(FuturesTradeSessionBarSignalBarrierRealtimeEvent barrier)
        {
            await handler.ReceiveBatch([barrier]);
            published.TrySetResult();
        }
        var actor = (IEventActor<FuturesTradeSessionBarSignalRealtimeActor>)handler.Actor;
        var source = RealtimeMailboxSafetyFixture.Trade(1) with
        {
            EntityId = new("ES20261218", date, AssetTypeId.Futures),
            Subject = new(ActorType.Realtime, FuturesMarketPriceUpdatedRealtimeEvent.Actor,
                FuturesMarketPriceUpdatedRealtimeEvent.Verb, "ES20261218-2026-11-30"),
            Price = new("ES20261218", 1, 1, AssetTypeId.Futures, date, null,
                new FuturesMarketTradeSnapshot(6100m, 1, 1, clock.GetUtcNow(), clock.GetUtcNow(),
                    NormalizedTradeAction.New, NormalizedTradeSide.Buy, NormalizedTradeConditionFlags.None, Guid.NewGuid(), 1))
        };
        await handler.Receive(source);
        Assert.Empty(handler.Persisted);
        await actor.OnStartup(handler.Context);
        Assert.False(clock.Created.Task.IsCompleted);
        await handler.ActivateApplication();
        try
        {
            await clock.Created.Task.WaitAsync(TimeSpan.FromSeconds(3));
            clock.Tick(close.AddSeconds(1));
            await Until(() => Volatile.Read(ref reads) >= 1);
            Assert.False(published.Task.IsCompleted);

            Volatile.Write(ref ready, 1);
            clock.Tick(close.AddSeconds(3));
            await published.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(7, handler.Persisted.Count);
            Assert.All(handler.Persisted, bar =>
            {
                Assert.Equal(close, bar.IntervalEndUtc);
                Assert.True(bar.IsComplete && bar.IsValid);
                Assert.Equal(close.AddMilliseconds(-100), bar.LastMarketEventUtc);
                Assert.Equal(1, bar.TradeCount);
            });

            // A subsequent temporary readiness loss also must not terminate the clock.
            Volatile.Write(ref ready, 0);
            var priorReads = Volatile.Read(ref reads);
            clock.Tick(close.AddSeconds(4));
            await Until(() => Volatile.Read(ref reads) > priorReads);
            Volatile.Write(ref ready, 1);
            priorReads = Volatile.Read(ref reads);
            clock.Tick(close.AddSeconds(5));
            await Until(() => Volatile.Read(ref reads) > priorReads);
            Assert.Equal(7, handler.Persisted.Count);
        }
        finally { await actor.OnShutdown(handler.Context); }
        var stoppedReads = Volatile.Read(ref reads);
        clock.Tick(close.AddSeconds(6));
        Assert.Equal(stoppedReads, Volatile.Read(ref reads));
        Assert.True(clock.Disposed);
    }

    static async Task Until(Func<bool> condition)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!condition()) await Task.Delay(1, deadline.Token);
    }

    sealed class BarrierClock(DateTimeOffset now) : TimeProvider
    {
        ManualTimer? timer;
        public TaskCompletionSource Created { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Disposed => timer?.Disposed == true;
        public override DateTimeOffset GetUtcNow() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            timer = new(callback, state); Created.TrySetResult(); return timer;
        }
        public void Tick(DateTimeOffset at) { now = at; timer?.Fire(); }
        sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            public bool Disposed { get; private set; }
            public bool Change(TimeSpan dueTime, TimeSpan period) => !Disposed;
            public void Fire() { if (!Disposed) callback(state); }
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
