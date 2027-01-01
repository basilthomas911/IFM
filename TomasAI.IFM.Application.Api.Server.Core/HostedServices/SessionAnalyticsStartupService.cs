using TomasAI.IFM.Application.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.HostedServices;

/// <summary>Attaches the API-owned analytics for each native market session, independently of provider readiness.</summary>
public sealed class SessionAnalyticsStartupService(IMarketSessionAnalyticsInitializer initializer,
    IFuturesMarketSessionAuthority sessions, IMarketDataApi market, IActorSupervisor supervisor,
    ILogger<SessionAnalyticsStartupService> logger,
    TomasAI.IFM.Application.Api.Server.Core.Startup.Application.StoredSessionIndicatorWarmup? warmup = null,
    TimeProvider? timeProvider = null, IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    DateOnly? initialized;
    DateOnly? warmed;
    DateTimeOffset nextWarmupAttempt = DateTimeOffset.MinValue;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
        {
            if (replayScheduler is null || !ReferenceEquals(replayScheduler.BusinessClock, clock))
                throw new InvalidOperationException("BACKTEST.SESSION_ANALYTICS.SCHEDULER_NOT_BOUND");
            using var registration = replayScheduler.Schedule(nameof(SessionAnalyticsStartupService), TimeSpan.Zero,
                TimeSpan.FromSeconds(5), async token =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, stoppingToken);
                    await MaintainAsync(linked.Token).ConfigureAwait(false);
                });
            try { await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        try
        {
            do
            {
                await MaintainAsync(stoppingToken).ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    async ValueTask MaintainAsync(CancellationToken stoppingToken)
    {
        var date = sessions.Current.ActiveValueDate;
        if (date is null) { initialized = null; warmed = null; return; }
        if (!supervisor.IsReady || !market.IsDatabentoFeedUp()) return;
        try
        {
            if (initialized != date)
            {
                await initializer.InitializeAsync(date.Value, stoppingToken).ConfigureAwait(false);
                initialized = date;
                logger.LogInformation("Session analytics attached for {ValueDate}; signal readiness remains independently qualified.", date);
            }
            if (warmup is not null && clock.GetUtcNow() >= nextWarmupAttempt)
            {
                nextWarmupAttempt = clock.GetUtcNow().AddMinutes(1);
                if (await warmup.WarmAsync(date.Value, stoppingToken).ConfigureAwait(false) && warmed != date)
                {
                    warmed = date;
                    logger.LogInformation("Strategy indicator warm-up completed for {ValueDate}.", date);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogError(error, "Session analytics initialization failed for {ValueDate}; attachment remains retryable.", date);
        }
    }
}
