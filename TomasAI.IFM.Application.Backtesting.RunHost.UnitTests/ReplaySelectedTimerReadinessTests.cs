using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Actors.Recovery;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual selected-scope roster, real scheduler and service failure.
/// Controlled registrations test readiness only, never historical business work.</summary>
public sealed class ReplaySelectedTimerReadinessTests
{
    static readonly DateTimeOffset At = new(2026, 11, 3, 23, 5, 2, TimeSpan.Zero);
    static readonly string[] ActiveOwners = ["IndicatorHealthMonitor", "TradeRealtimeCacheExpiryService",
        "PortfolioDecisionStatePreparationService", "WorkflowRuntimeRecoveryService", "IntrinsicTimeSignalQueueRecoveryService",
        "DailyFuturesFlattenService", "StrategyExecutionHandoffRecoveryService",
        "WorkflowPublicationRecoveryService", "FuturesTradeSessionBarSignalRealtimeActor", "FuturesTdiSignalRealtimeActor"];

    [Fact]
    public void FileReplayScopeAndReadinessShareActiveServiceAndActorTypesAndExcludeTheLiveStage3Guardian()
    {
        var scope = ApplicationAnalyticsScope.ForEsDailyReplay(new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)));
        Assert.Equal(ActiveOwners.Order(), ApplicationAnalyticsScope.RequiredLogicalTimerOwners.Order());
        Assert.Equal(ApplicationAnalyticsScope.RequiredLogicalTimerOwners,
            ApplicationAnalyticsScope.RequiredLogicalTimerServices.Concat(ApplicationAnalyticsScope.RequiredLogicalTimerActors).Select(type => type.Name));
        Assert.Equal(2, ApplicationAnalyticsScope.RequiredLogicalTimerActors.Count);
        Assert.False(scope.Runs(typeof(WorkflowInputPreparationService)));
        Assert.Contains("pinned ES/Daily", ApplicationAnalyticsScope.InactiveServiceReason(typeof(WorkflowInputPreparationService)));
        Assert.All(ApplicationAnalyticsScope.RequiredLogicalTimerServices, type =>
        { Assert.True(typeof(IHostedService).IsAssignableFrom(type)); Assert.True(scope.Runs(type)); Assert.False(scope.Initializes(type)); });
        Assert.False(scope.Runs(typeof(RealtimePublicationRecoveryService)));
        Assert.False(scope.Initializes(typeof(RealtimePublicationRecoveryService)));
        Assert.Contains("unpausable live Stage3", ApplicationAnalyticsScope.InactiveServiceReason(typeof(RealtimePublicationRecoveryService)));
        Assert.All(ApplicationAnalyticsScope.RequiredLogicalTimerServices, type => Assert.Null(ApplicationAnalyticsScope.InactiveServiceReason(type)));
    }

    public static IEnumerable<object[]> EachActiveOwner() => ActiveOwners.Select(owner => new object[] { owner });

    [Theory]
    [MemberData(nameof(EachActiveOwner))]
    public async Task EveryActiveOwnerRemainsRequiredAtTheActualSchedulerGate(string missing)
    {
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, work);
        List<IDisposable> registrations = [];
        try
        {
            foreach (var owner in ActiveOwners.Where(owner => owner != missing))
                registrations.Add(scheduler.Schedule(owner, TimeSpan.Zero, TimeSpan.FromSeconds(1), _ => ValueTask.CompletedTask));
            var error = await Assert.ThrowsAsync<TimeoutException>(() => scheduler.WaitForOwnersAsync(
                ApplicationAnalyticsScope.RequiredLogicalTimerOwners, TimeSpan.FromMilliseconds(100), default));
            Assert.Equal("REPLAY.BUSINESS_TIMER_OWNERS_NOT_READY:" + missing, error.Message);
            registrations.Add(scheduler.Schedule(missing, TimeSpan.Zero, TimeSpan.FromSeconds(1), _ => ValueTask.CompletedTask));
            await scheduler.WaitForOwnersAsync(ApplicationAnalyticsScope.RequiredLogicalTimerOwners, TimeSpan.FromSeconds(1), default);
            Assert.DoesNotContain(nameof(RealtimePublicationRecoveryService), scheduler.RegisteredOwners);
            Assert.Equal(At, clock.GetUtcNow()); Assert.Equal(0, barrier.OutstandingCount);
        }
        finally { foreach (var registration in registrations) registration.Dispose(); }
    }

    [Fact]
    public async Task FaultedActualActiveServiceCannotSatisfyReadinessByBeingConstructedOrStarted()
    {
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, work);
        var original = new InvalidOperationException("Controlled active service construction failure");
        using var service = new WorkflowPublicationRecoveryService(() => throw original,
            NullLogger<WorkflowPublicationRecoveryService>.Instance, clock, scheduler);
        await service.StartAsync(default);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteTask!);
        Assert.Same(original, error);
        var blocked = await Assert.ThrowsAsync<TimeoutException>(() => scheduler.WaitForOwnersAsync(
            ApplicationAnalyticsScope.RequiredLogicalTimerOwners, TimeSpan.FromMilliseconds(100), default));
        Assert.Contains(nameof(WorkflowPublicationRecoveryService), blocked.Message);
        Assert.Empty(scheduler.RegisteredOwners); Assert.Equal(At, clock.GetUtcNow());
    }
}
