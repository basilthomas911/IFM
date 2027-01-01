using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.ScheduledTask.Run.Query;
using TomasAI.IFM.Application.Api.Server.Core.Hosting;
using TomasAI.IFM.Domain.MarketData.Query;

namespace TomasAI.IFM.Application.Api.Server.Core.MarketData.Sessions;

/// <summary>
/// Keeps the API process's authoritative futures-session snapshot current at
/// market open/close boundaries and during bounded clock reconciliation.
/// </summary>
public sealed class FuturesMarketSessionAuthorityHostedService(
    FuturesMarketSessionAuthority authority,
    TimeProvider timeProvider,
    ILogger<FuturesMarketSessionAuthorityHostedService> logger,
    TomasAI.IFM.Domain.SystemAdmin.Shared.ScheduledTask.Contracts.IScheduledTaskReadStore? taskReads = null,
    IHostEnvironment? environment = null,IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    static readonly TimeSpan ReconciliationInterval = TimeSpan.FromMinutes(1);
    static readonly TimeSpan BoundarySettleDelay = TimeSpan.FromMilliseconds(100);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RestoreCompletedEndOfDayAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = authority.Refresh();
            logger.LogInformation(
                "{Component}.{Method} "+"Authoritative futures session initialized at revision {Revision}: operational {OperationalValueDate}, active {ActiveValueDate}, state {MarketState}, next transition {NextTransitionUtc}.",nameof(FuturesMarketSessionAuthorityHostedService),nameof(StartAsync),                snapshot.Revision,                snapshot.OperationalValueDate,                snapshot.ActiveValueDate,                snapshot.State,                snapshot.NextTransitionUtc);
            await base.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("{Component}.{Method} "+"Futures market-session authority startup was cancelled by API shutdown.",nameof(FuturesMarketSessionAuthorityHostedService),nameof(StartAsync));
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,                "{Component}.{Method} "+"Futures market-session authority failed to start; the API host will remain running.",nameof(FuturesMarketSessionAuthorityHostedService),nameof(StartAsync));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var current=authority.Current;
            var first=true;
            await BusinessServiceSchedule.RunAdaptiveAsync(nameof(FuturesMarketSessionAuthorityHostedService),timeProvider,replayScheduler,async token=>
            {
                if(!first)
                {
                    await RestoreCompletedEndOfDayAsync(token).ConfigureAwait(false);
                    var previousRevision=current.Revision;
                    current=authority.Refresh();
                    if(current.Revision!=previousRevision)
                        logger.LogInformation("Authoritative futures session advanced to revision {Revision}: operational {OperationalValueDate}, active {ActiveValueDate}, state {MarketState}, next transition {NextTransitionUtc}.",
                            current.Revision,current.OperationalValueDate,current.ActiveValueDate,current.State,current.NextTransitionUtc);
                }
                first=false;
                var transition=new DateTimeOffset(DateTime.SpecifyKind(current.NextTransitionUtc,DateTimeKind.Utc));
                var untilTransition=transition-timeProvider.GetUtcNow()+BoundarySettleDelay;
                return untilTransition<=TimeSpan.Zero?BoundarySettleDelay:untilTransition<ReconciliationInterval?untilTransition:ReconciliationInterval;
            },stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("{Component}.{Method} "+"Futures market-session authority stopped during API shutdown.",nameof(FuturesMarketSessionAuthorityHostedService),nameof(ExecuteAsync));
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,                "{Component}.{Method} "+"Futures market-session authority failed unexpectedly; the API host will remain running.",nameof(FuturesMarketSessionAuthorityHostedService),nameof(ExecuteAsync));
        }
    }
    /// <summary>Restores the latest successful close without rewinding the current session; storage failures remain observable.</summary>
    private async Task RestoreCompletedEndOfDayAsync(CancellationToken cancellationToken)
    {
        if (taskReads is null || environment is null) return;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var completed = await taskReads.GetCompletedMarketCloseAsync(environment.EnvironmentName, deadline.Token).ConfigureAwait(false);
            if (completed is { } valueDate) authority.ApplyCompletedEndOfDay(valueDate);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            logger.LogError(exception, "{Component}.{Method} EOD completion could not be restored for {Environment}; operational value date remains {ValueDate}",
                nameof(FuturesMarketSessionAuthorityHostedService), nameof(RestoreCompletedEndOfDayAsync), environment.EnvironmentName, authority.Current.OperationalValueDate);
        }
    }
}
