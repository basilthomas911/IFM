using NSubstitute;
using SimpleInjector;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual actor, bar registry, logical scheduler and production indicator kernels;
/// command transport is an awaited test boundary, not a database or full-host qualification.</summary>
public sealed class ReplayBarBarrierSchedulingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RealActorContainerCrossWiresOnlyTheExplicitRunOwnedScheduler(bool replay)
    {
        using var s = new Scope(); using var actors = new SimpleInjector.Container();
        var services = new ServiceCollection();
        if (replay) services.AddSingleton<IReplayBusinessScheduler>(s.Scheduler);
        services.AddSimpleInjector(actors, options => options.DisposeContainerWithServiceProvider = false);
        actors.RegisterInstance(Substitute.For<IActorSupervisor>());
        actors.RegisterInstance(s.Handler.Context.Accumulators);
        TimeProvider clock = replay ? s.Clock : TimeProvider.System;
        actors.RegisterInstance<TimeProvider>(clock);
        actors.RegisterInstance<Microsoft.Extensions.Logging.ILogger<FuturesTradeSessionBarSignalRealtimeActor>>(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FuturesTradeSessionBarSignalRealtimeActor>.Instance);
        TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.TradeSessionBarActorContextRegistration.Register(actors, clock);
        using var provider = services.BuildServiceProvider(); provider.UseSimpleInjector(actors);
        actors.Verify();
        var context = Assert.IsType<FuturesTradeSessionBarSignalRealtimeContext>(actors.GetInstance<IRealtimeActorContext<FuturesTradeSessionBarSignalRealtimeActor>>());
        Assert.Same(context, actors.GetInstance<IEventActorContext<FuturesTradeSessionBarSignalRealtimeActor>>());
        if (replay) { Assert.Same(s.Scheduler, context.ReplayScheduler); Assert.Same(s.Clock, context.ReplayScheduler!.BusinessClock); }
        else Assert.Null(context.ReplayScheduler);
    }

    [Fact]
    public async Task RetiredStartupScopeNeverLeaksIntoLaterBarAndIndicatorBoundaries()
    {
        using var s = new Scope();
        var ema = new Dictionary<TimeFrameType, FuturesEmaAccumulatorCheckpoint>();
        var atr = new Dictionary<TimeFrameType, FuturesAtrAccumulatorCheckpoint>();
        var appliedFrames = new List<Guid>();
        s.Handler.Context.RequestAsync<PublishFuturesTradeSessionBarCommand, FuturesTradeSessionBarEntityId>(Arg.Any<PublishFuturesTradeSessionBarCommand>())
            .Returns(call =>
            {
                var bar = call.Arg<PublishFuturesTradeSessionBarCommand>().Bar;
                var next = FuturesEmaAccumulator.Apply(ema.GetValueOrDefault(bar.TimeFrame), bar);
                ema[bar.TimeFrame] = next.FuturesEmaCheckpoint;
                Assert.True(FuturesAtrWilderAccumulator.TryApply(bar, 2, atr.GetValueOrDefault(bar.TimeFrame), out var range));
                atr[bar.TimeFrame] = range.Checkpoint;
                appliedFrames.Add(s.Clock.ReplayFrameId!.Value);
                s.Handler.Persisted.Add(bar);
                return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceOk<GuidResult>(new GuidResult(Guid.NewGuid())));
            });
        var startup = s.Barrier.BeginFrame(s.Clock.Identity, 1);
        using (s.Registry.EnterRoot(startup)) { await s.Handler.ActivateApplication(); }
        startup.CompleteAfterDurableEffectsRegistered();
        // Startup's frame scope is now disposed. Every send must capture its own later frame.
        var ordinal = 0;
        for (var second = 1; second <= 902; second++)
        {
            s.Clock.AdvanceClockTo(s.Start.AddSeconds(second));
            var frame = s.Barrier.BeginFrame(s.Clock.Identity, second + 1);
            using (s.Registry.EnterRoot(frame))
            {
                // No trade crosses these boundaries: the actual two-second recovery
                // window must be closed by the awaited timer, not by the next trade.
                if (second < 900 && second % 300 >= 3) await s.Handler.Receive(s.Trade(second, ++ordinal));
                await s.Scheduler.DispatchDueAsync(frame, default);
                Assert.All(s.Origins.TakeLast(1), origin => Assert.Equal(frame.FrameId, origin.ReplayFrameId));
                if (second > 300 && second % 300 == 2)
                    foreach (var tf in new[] { TimeFrameType.FifteenSeconds, TimeFrameType.OneMinute, TimeFrameType.FiveMinutes })
                    {
                        Assert.Equal(s.Clock.GetUtcNow().AddSeconds(-2), ema[tf].LastIntervalEndUtc);
                        Assert.Equal(s.Clock.GetUtcNow().AddSeconds(-2), atr[tf].LastIntervalEndUtc);
                    }
            }
            frame.CompleteAfterDurableEffectsRegistered();
            Assert.Equal(0, s.Barrier.OutstandingCount);
        }
        Assert.DoesNotContain(startup.FrameId, appliedFrames);
        Assert.All(new[] { TimeFrameType.FifteenSeconds, TimeFrameType.OneMinute, TimeFrameType.FiveMinutes }, tf => Assert.NotNull(atr[tf].CurrentAtr));
        await s.StopAsync(); Assert.Empty(s.Scheduler.RegisteredOwners);
    }

    [Fact]
    public async Task ShutdownJoinsAnAlreadyAdmittedBarrierAndUnregistersFutureWork()
    {
        using var s = new Scope(); var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Handler.Context.SendAsync<FuturesTradeSessionBarSignalBarrierRealtimeEvent, FuturesTradeSessionBarAccumulatorEntityId>(Arg.Any<FuturesTradeSessionBarSignalBarrierRealtimeEvent>())
            .Returns(_ => { called.TrySetResult(); return new ValueTask(release.Task); });
        var startup = s.Barrier.BeginFrame(s.Clock.Identity, 1);
        using (s.Registry.EnterRoot(startup)) { await s.Handler.ActivateApplication(); await s.Handler.Receive(s.Trade(1)); }
        startup.CompleteAfterDurableEffectsRegistered();
        s.Clock.AdvanceClockTo(s.Start.AddSeconds(1)); var frame = s.Barrier.BeginFrame(s.Clock.Identity, 2);
        using (s.Registry.EnterRoot(frame))
        {
            var dispatch = s.Scheduler.DispatchDueAsync(frame, default).AsTask();
            await called.Task.WaitAsync(TimeSpan.FromSeconds(3));
            var stop = s.StopAsync().AsTask(); Assert.False(stop.IsCompleted); Assert.False(dispatch.IsCompleted);
            release.SetResult(); await dispatch; await stop;
        }
        frame.CompleteAfterDurableEffectsRegistered(); Assert.Empty(s.Scheduler.RegisteredOwners); Assert.Null(s.Clock.NextTimerUtc);
    }

    [Fact]
    public async Task RetiredActorGenerationCannotPublishFromALaterTimerFrame()
    {
        using var s = new Scope(); var startup = s.Barrier.BeginFrame(s.Clock.Identity, 1);
        using (s.Registry.EnterRoot(startup)) { await s.Handler.ActivateApplication(); await s.Handler.Receive(s.Trade(1)); }
        startup.CompleteAfterDurableEffectsRegistered();
        s.Handler.Actor.RetireRealtimeGeneration();
        s.Clock.AdvanceClockTo(s.Start.AddSeconds(1)); var frame = s.Barrier.BeginFrame(s.Clock.Identity, 2);
        using (s.Registry.EnterRoot(frame))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.Scheduler.DispatchDueAsync(frame, default).AsTask());
        frame.CompleteAfterDurableEffectsRegistered();
        Assert.Empty(s.Origins); Assert.Empty(s.Handler.Persisted); await s.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplayClockWithMissingOrForeignSchedulerFailsClosed(bool missing)
    {
        using var s = new Scope(); using var foreign = new Scope();
        s.Handler.Context.ReplayScheduler.Returns(missing ? null : foreign.Scheduler);
        var error = Assert.Throws<System.Reflection.TargetInvocationException>(() => s.Handler.ActivateApplication());
        Assert.Equal("REPLAY.BAR_BARRIER.SCHEDULER_NOT_BOUND", error.InnerException!.Message);
        await s.StopAsync();
    }

    sealed class Scope : IDisposable
    {
        internal readonly DateTimeOffset Start = new(2026, 11, 3, 23, 0, 0, TimeSpan.Zero);
        internal readonly ReplayTimeProvider Clock;
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal readonly RealtimeMailboxSafetyFixture.Handler Handler = new();
        internal readonly List<MessageOrigin> Origins = [];
        internal Scope()
        {
            Clock = new(Start, new(Guid.NewGuid(), 1)); Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Scheduler = new(Clock, Barrier, Registry);
            Handler.Context.TimeProvider.Returns(Clock); Handler.Context.ReplayScheduler.Returns(Scheduler); Handler.Context.IsReady.Returns(true);
            Handler.Context.Accumulators.Returns(new TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model.FuturesTradeSessionBarAccumulatorRegistry(
                new CmeFuturesMarketSessionCalendar(), new TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model.PrefixFuturesTradeSessionBarSeriesResolver(
                    new Dictionary<string, TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketSeriesIdentity>
                    { ["ES"] = TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketSeriesIdentity.ForContract("ES20261218") }), Clock));
            Handler.Context.SendAsync<FuturesTradeSessionBarSignalBarrierRealtimeEvent, FuturesTradeSessionBarAccumulatorEntityId>(Arg.Any<FuturesTradeSessionBarSignalBarrierRealtimeEvent>())
                .Returns(call => new ValueTask(PublishAsync(call.Arg<FuturesTradeSessionBarSignalBarrierRealtimeEvent>())));
        }
        async Task PublishAsync(FuturesTradeSessionBarSignalBarrierRealtimeEvent barrier)
        { Origins.Add(MessageOrigins.ForPublication(barrier, Clock)!); await Handler.ReceiveBatch([barrier]); }
        internal FuturesMarketPriceUpdatedRealtimeEvent Trade(int sequence, int? ordinal = null)
        {
            var time = Start.AddSeconds(sequence);
            return RealtimeMailboxSafetyFixture.Trade(sequence) with
            {
                EntityId = new("ES20261218", new(2026, 11, 4), AssetTypeId.Futures),
                Price = new("ES20261218", 1, 1, AssetTypeId.Futures, new(2026, 11, 4), null,
                    new FuturesMarketTradeSnapshot(6100m + sequence % 11, 1, ordinal ?? sequence, time, time,
                        NormalizedTradeAction.New, NormalizedTradeSide.Buy, NormalizedTradeConditionFlags.None,
                        new("0dd12a24-e00b-4277-bccd-52b52aca2b2d"), ordinal ?? sequence))
            };
        }
        internal ValueTask StopAsync() => ((IEventActor<FuturesTradeSessionBarSignalRealtimeActor>)Handler.Actor).OnShutdown(Handler.Context);
        public void Dispose() => Scheduler.Dispose();
    }
}
