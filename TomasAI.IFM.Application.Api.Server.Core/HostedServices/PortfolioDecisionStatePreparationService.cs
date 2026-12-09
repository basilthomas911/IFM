using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.HostedServices;

/// <summary>Prepares authoritative cash/capacity generations independently of the strategy decision runner.</summary>
public sealed partial class PortfolioDecisionStatePreparationService(PortfolioOrderCompositionStore store,
    PortfolioDecisionStateCache cache, IntrinsicTimeStrategyWorkflowOptions options,
    ILogger<PortfolioDecisionStatePreparationService> logger, TimeProvider? timeProvider = null,
    IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
        {
            if (replayScheduler is null || !ReferenceEquals(replayScheduler.BusinessClock, clock))
                throw new InvalidOperationException("BACKTEST.PORTFOLIO_INPUTS.SCHEDULER_NOT_BOUND");
            using var registration = replayScheduler.Schedule(nameof(PortfolioDecisionStatePreparationService), TimeSpan.Zero,
                TimeSpan.FromSeconds(1), async token =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, stoppingToken);
                    await RunOnceAsync(linked.Token).ConfigureAwait(false);
                });
            try { await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            await RunOnceAsync(stoppingToken).ConfigureAwait(false);
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
    async Task RunOnceAsync(CancellationToken token)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity { ReplayFrameId: null })
            throw new InvalidOperationException("BACKTEST.PORTFOLIO_INPUTS.FRAME_REQUIRED");
        if (!options.Enabled) return;
        foreach (var portfolio in PortfolioIds(options))
        {
            try { cache.Publish(await store.ReadDecisionStateAsync(portfolio, token).ConfigureAwait(false)); }
            catch (Exception error) when (!token.IsCancellationRequested) { StateUnavailable(logger, portfolio, error); }
        }
    }
    internal static int[] PortfolioIds(IntrinsicTimeStrategyWorkflowOptions options)
    {
        var assigned = options.Assignments.Select(value => value.PortfolioId);
        // Required assignments are published only after provisioning has qualified
        // their financial authority. The fallback ID is not an assigned portfolio.
        return (options.RequiresAssignment ? assigned : assigned.Append(options.PortfolioId)).Distinct().ToArray();
    }
    [LoggerMessage(Level = LogLevel.Warning, Message = "Financial decision inputs unavailable for portfolio {PortfolioId}.")]
    static partial void StateUnavailable(ILogger logger, int portfolioId, Exception error);
}
