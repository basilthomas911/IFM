using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Actors.Recovery;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class RealtimePublicationRecoveryReplayTests
{
    [Fact]
    public async Task ActualRecoveryRequestRunsOnlyInItsLogicalFrameAndIsAwaited()
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        using var scheduler = new ReplayBusinessScheduler(clock, barrier, registry);
        var publisher = Substitute.For<ITickAggregationEventPublisher, ITickAggregationPublisherDiagnostics>();
        ((ITickAggregationPublisherDiagnostics)publisher).GetSnapshot().Returns(new RealtimeTickPublisherSnapshot(
            true, true, true, true, false, 10, 1, 1, TimeSpan.Zero, TimeSpan.Zero, 1, 0, 0, 0, 0, 0, 0, 1,
            RealtimeTickPublisherFailure.TransportFailed, "Synthetic failure") { ResetRequired = true, FirstFailureUtc = clock.GetUtcNow().UtcDateTime });
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = new(2026, 11, 4) });
        var watchdog = new DatabentoMarketDataWatchdogService(Substitute.For<IDatabentoLifecycleRuntime>(), Substitute.For<IMarketDataServiceStore>(),
            sessions, Substitute.For<IDatabentoWatchdogPublisher>(), new MarketOutlookProcessorMetrics(), new(), new(), clock,
            NullLogger<DatabentoMarketDataWatchdogService>.Instance);
        var request = Substitute.For<IDatabentoRecoveryRequester>();
        var release = new TaskCompletionSource<DatabentoRecoveryRequestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid? frame = null;
        request.HardResetRecoveryAsync(Arg.Any<DatabentoHardRecoveryRequest>(), Arg.Any<CancellationToken>()).Returns(_ =>
        { frame = clock.ReplayFrameId; return release.Task; });
        using var service = new RealtimePublicationRecoveryService(publisher, sessions, watchdog, clock,
            NullLogger<RealtimePublicationRecoveryService>.Instance, request, scheduler);
        await service.StartAsync(default);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (clock.NextTimerUtc is null) await Task.Delay(10, timeout.Token);
            Assert.Empty(request.ReceivedCalls());
            var root = barrier.BeginFrame(clock.Identity, 1);
            using (registry.EnterRoot(root))
            {
                var callback = scheduler.DispatchDueAsync(root, timeout.Token).AsTask();
                Assert.Equal(root.FrameId, frame); Assert.False(callback.IsCompleted);
                release.SetResult(new(Guid.NewGuid(), DatabentoRecoveryRequestOutcome.FullyHealthy, null, "Synthetic joined recovery boundary"));
                await callback;
            }
            root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, barrier.OutstandingCount);
        }
        finally { release.TrySetCanceled(); await service.StopAsync(default); watchdog.Dispose(); }
        Assert.Null(clock.NextTimerUtc);
    }
}
