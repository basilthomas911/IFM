using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Framework.MarketData.ReferenceData;

namespace TomasAI.IFM.Application.Api.Server.Core.MarketData.Treasury;

/// <summary>Submits durable imports and warms pricing asynchronously after actor bootstrap.</summary>
public sealed class UsTreasuryRefreshHostedService(
    IApplicationBootstrapReadiness readiness,
    IFmpMarketDataImportCoordinator imports,
    TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi marketData,
    TreasuryPublicationPolicy publication,
    TimeProvider clock,
    ILogger<UsTreasuryRefreshHostedService> logger, IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await BusinessServiceSchedule.RunAdaptiveAsync(nameof(UsTreasuryRefreshHostedService),clock,replayScheduler,async stoppingToken =>
        {
            var delay = TimeSpan.FromMinutes(5);
            try
            {
                if (!await readiness.IsHealthyAsync(stoppingToken).ConfigureAwait(false))
                    delay = TimeSpan.FromSeconds(10);
                else
                {
                    var required = publication.RequiredValueDate(clock.GetUtcNow());
                    // Submission is not completion. The existing terminal event -> DownloadLog command ->
                    // durable projector path records acquisition and persistence, including provider failure.
                    var submitted = await imports.ImportAsync(new(required, required, IncludeEconomicCalendar: false),
                        stoppingToken).ConfigureAwait(false);
                    logger.LogInformation("{Component}.{Method} "+"Official Treasury import for {ValueDate}: {Submitted} submitted, {Rejected} rejected. Completion is recorded in DownloadLog under USTreasury.",nameof(UsTreasuryRefreshHostedService),nameof(ExecuteAsync),                        required,submitted.SubmittedCommands,submitted.RejectedSubmissions);
                    var warmed = await marketData.WarmTreasuryPricingAsync(stoppingToken).ConfigureAwait(false);
                    // A response first observed after the frozen valuation is usable on the next valuation.
                    if (warmed.Error == "TreasuryStale")
                        warmed = await marketData.WarmTreasuryPricingAsync(stoppingToken).ConfigureAwait(false);
                    if (!warmed.Succeeded)
                        logger.LogWarning("{Component}.{Method} "+"Official Treasury pricing warm-up is unavailable: {Reason}.",nameof(UsTreasuryRefreshHostedService),nameof(ExecuteAsync),warmed.Error);
                    else
                    {
                        logger.LogInformation("Official Treasury pricing ready: ValueDate={ValueDate}; ObservedAtUtc={ObservedAtUtc}; ValidUntilUtc={ValidUntilUtc}.",
                            warmed.Rate!.ValueDate,warmed.Rate.ObservedAtUtc,warmed.ValidUntilUtc);
                        if (submitted.RejectedSubmissions == 0) delay = TimeSpan.FromMinutes(30);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                logger.LogWarning(error,"{Component}.{Method} "+"Official Treasury refresh failed; the worker will retry and pricing retains its freshness checks.",nameof(UsTreasuryRefreshHostedService),nameof(ExecuteAsync));
            }
            return delay;
        },stoppingToken).ConfigureAwait(false);
    }
}
