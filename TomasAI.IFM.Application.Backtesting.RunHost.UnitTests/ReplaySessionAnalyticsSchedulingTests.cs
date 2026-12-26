using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplaySessionAnalyticsSchedulingTests
{
    [Fact]
    public async Task Session_analytics_runs_in_the_current_logical_frame_and_scheduler_awaits_its_work()
    {
        var start = DateTimeOffset.Parse("2026-11-04T14:30:00Z"); var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(start, identity); var barrier = new ReplayCausalBarrier(identity);
        var registry = new ReplayCausalWorkRegistry(clock, barrier);
        using var scheduler = new ReplayBusinessScheduler(clock, barrier, registry);
        var initializer = Substitute.For<IMarketSessionAnalyticsInitializer>(); var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        var market = Substitute.For<IMarketDataApi>(); var supervisor = Substitute.For<IActorSupervisor>();
        supervisor.IsReady.Returns(true); market.IsDatabentoFeedUp().Returns(true);
        var first = new DateOnly(2026, 11, 4); var next = first.AddDays(1);
        sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = first, OperationalValueDate = first });
        var admitted = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        initializer.InitializeAsync(first, Arg.Any<CancellationToken>()).Returns(async _ => {
            admitted.TrySetResult(clock.ReplayFrameId!.Value); await release.Task; });
        using var service = new SessionAnalyticsStartupService(initializer, sessions, market, supervisor,
            NullLogger<SessionAnalyticsStartupService>.Instance, timeProvider: clock, replayScheduler: scheduler);
        await service.StartAsync(default);
        try
        {
            await scheduler.WaitForOwnersAsync([nameof(SessionAnalyticsStartupService)], TimeSpan.FromSeconds(3), default);
            var frame = barrier.BeginFrame(identity, 1);
            using (registry.EnterRoot(frame))
            {
                var work = scheduler.DispatchDueAsync(frame, default).AsTask();
                Assert.Equal(frame.FrameId, await admitted.Task.WaitAsync(TimeSpan.FromSeconds(3)));
                Assert.False(work.IsCompleted); release.SetResult(); await work;
            }
            frame.CompleteAfterDurableEffectsRegistered();
            sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = next, OperationalValueDate = next });
            clock.AdvanceClockTo(start.AddSeconds(5)); var second = barrier.BeginFrame(identity, 2);
            using (registry.EnterRoot(second)) await scheduler.DispatchDueAsync(second, default);
            second.CompleteAfterDurableEffectsRegistered();
            await initializer.Received(1).InitializeAsync(first, Arg.Any<CancellationToken>());
            await initializer.Received(1).InitializeAsync(next, Arg.Any<CancellationToken>());
            Assert.Equal(0, barrier.OutstandingCount);
        }
        finally { release.TrySetResult(); await service.StopAsync(default); }
        Assert.Empty(scheduler.RegisteredOwners);
    }

    [Fact]
    public async Task Frame_clock_cannot_fall_back_to_a_physical_background_timer()
    {
        var clock = new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"), new(Guid.NewGuid(), 1));
        using var service = new SessionAnalyticsStartupService(Substitute.For<IMarketSessionAnalyticsInitializer>(),
            Substitute.For<IFuturesMarketSessionAuthority>(), Substitute.For<IMarketDataApi>(), Substitute.For<IActorSupervisor>(),
            NullLogger<SessionAnalyticsStartupService>.Instance, timeProvider: clock);
        await service.StartAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(3)));
        await service.StopAsync(default);
    }
}
