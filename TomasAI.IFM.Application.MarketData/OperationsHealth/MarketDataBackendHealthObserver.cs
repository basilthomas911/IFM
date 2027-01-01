using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.MarketData.OperationsHealth;
/// <summary>Projects remote worker observations into the existing operations screen without owning recovery.</summary>
public sealed class MarketDataBackendHealthObserver(IMarketDataApi api, MarketDataOperationsHealthService health,
    IMarketOutlookOperations outlook, IFuturesMarketSessionAuthority sessions, ITickAggregationEventPublisher publisher,
    TimeProvider time, ILogger<MarketDataBackendHealthObserver> logger,IReplayBusinessScheduler? replayScheduler=null) : BackgroundService
{
    /// <summary>Captures a passive Host snapshot for an explicit Operations read.</summary>
    public async Task ObserveOnceAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        var status = await api.GetBackendStatusAsync(deadline.Token).ConfigureAwait(false);
        health.ObserveRuntime(sessions.Current, new DatabentoLifecycleSnapshot
        {
            State = status.Datasets.All(x => x.Healthy) ? DatabentoLifecycleState.Healthy : DatabentoLifecycleState.Degraded,
            StateRevision = status.Revision, ValueDate = status.ValueDate, CorrelationId = status.HostInstanceId,
            NativeGeneration = Guid.Empty, RecoveryAttempt = 0, Reason = "Recovery owned by MarketData Host.", ChangedOnUtc = time.GetUtcNow().UtcDateTime
        }, status.WorkerObservations?.Select(Databento.Workers.MarketDataHostConnection.Decode<Databento.Workers.DatasetWorkerProcessSnapshot>).ToArray() ?? [],
            outlook.GetMetrics(), (publisher as ITickAggregationPublisherDiagnostics)?.GetSnapshot(), new() { Enabled = true }, status);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await JoinedBusinessSchedule.RunAsync(nameof(MarketDataBackendHealthObserver),TimeSpan.FromSeconds(15),time,replayScheduler,async stoppingToken=>
        {
            try
            {
                await ObserveOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(error, "MarketData Host operations observation unavailable."); }
        },stoppingToken).ConfigureAwait(false);
    }
}
