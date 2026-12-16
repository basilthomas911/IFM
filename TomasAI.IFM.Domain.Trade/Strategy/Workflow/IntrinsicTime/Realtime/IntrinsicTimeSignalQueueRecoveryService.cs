using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;

/// <summary>Retires legacy pending ITI markers without dispatching historical market intent.</summary>
public sealed class IntrinsicTimeSignalQueueRecoveryService(IPostgresEventTransaction transactions,
    TimeProvider clock, ILogger<IntrinsicTimeSignalQueueRecoveryService> logger,
    IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    internal const string RequestSource = "IntrinsicTimeSignalQueueRecovery";
    string afterEntity = string.Empty;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "A failed retirement must not block other entities; the marker is retried on the next pass.")]
    internal async Task RunOnceAsync(CancellationToken token)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity { ReplayFrameId: null })
            throw new InvalidOperationException("BACKTEST.ITI_QUEUE_RECOVERY.FRAME_REQUIRED");
        var page = await transactions.ExecuteOnceAsync((db, ct) => db.QueryAsync(TradeDbSql.ReadPendingIntrinsicTimeSignalQueues,
            [afterEntity], row => row.GetString(0), ct), token).ConfigureAwait(false);
        foreach (var row in page)
        {
            token.ThrowIfCancellationRequested();
            afterEntity = row;
            try
            {
                // Only the obsolete intent marker is removed. Workflow events, orders,
                // reservations, fills and financial recovery state remain owned by their stores.
                await transactions.ExecuteOnceAsync((db, ct) =>
                    db.ExecuteAsync(TradeDbSql.ClearIntrinsicTimeSignalQueuePending, [row], ct), token).ConfigureAwait(false);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                logger.LogWarning(error, "Legacy ITI marker retirement remains pending for {WorkflowEntityId}.", row);
            }
        }
        if (page.Count < 64)
            afterEntity = string.Empty;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The hosted retirement loop retries transient failures on its next pass.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
        {
            if (replayScheduler is null || !ReferenceEquals(replayScheduler.BusinessClock, clock))
                throw new InvalidOperationException("BACKTEST.ITI_QUEUE_RECOVERY.SCHEDULER_NOT_BOUND");
            using var registration = replayScheduler.Schedule(nameof(IntrinsicTimeSignalQueueRecoveryService), TimeSpan.Zero,
                TimeSpan.FromSeconds(2), async token =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, stoppingToken);
                    await RunOnceAsync(linked.Token).ConfigureAwait(false);
                });
            try { await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        using var interval = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try { await RunOnceAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogWarning(error, "Legacy ITI marker retirement will retry."); }
        }
        while (await interval.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
