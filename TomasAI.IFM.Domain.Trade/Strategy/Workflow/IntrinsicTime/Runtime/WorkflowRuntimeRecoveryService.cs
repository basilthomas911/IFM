using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;

/// <summary>Restart/outcome reconciliation is outside decisions; it never reruns a calculator or replaces an operation ID.</summary>
public sealed partial class WorkflowRuntimeRecoveryService(IPostgresEventTransaction transactions,
    WorkflowLocalDispatcher dispatcher, WorkflowResidentStateRegistry resident, IntrinsicTimeStrategyWorkflowOptions options,
    ILogger<WorkflowRuntimeRecoveryService> logger, TimeProvider? timeProvider = null,
    IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    Guid after;
    bool startupScanComplete;
    readonly Dictionary<Guid, IntrinsicTimeStrategyWorkflowView> deferred = [];
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
        {
            if (replayScheduler is null || !ReferenceEquals(replayScheduler.BusinessClock, clock))
                throw new InvalidOperationException("BACKTEST.WORKFLOW_RECOVERY.SCHEDULER_NOT_BOUND");
            using var registration = replayScheduler.Schedule(nameof(WorkflowRuntimeRecoveryService), TimeSpan.Zero,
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
    async Task RunOnceAsync(CancellationToken stoppingToken)
    {
            if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity { ReplayFrameId: null })
                throw new InvalidOperationException("BACKTEST.WORKFLOW_RECOVERY.FRAME_REQUIRED");
            // Disabling new starts must not abandon already-approved or uncertain financial operations.
            if (!options.LocalDecisionRuntimeEnabled || !dispatcher.ReadyForRecovery) return;
            try
            {
                await ReconcileUncertainAsync(stoppingToken).ConfigureAwait(false);
                if (startupScanComplete)
                {
                    var pending = deferred.Values.Concat(resident.ActiveViews().Where(value => value.DecisionRuntimeVersion > 0
                        && value.EntryCommit is { Phase: WorkflowEntryCommitPhase.Approved or WorkflowEntryCommitPhase.OutcomeUnknown }))
                        .DistinctBy(value => value.WorkflowId).Take(64).ToArray();
                    foreach (var view in pending) await RecoverIndependentAsync(view, stoppingToken).ConfigureAwait(false);
                    return;
                }
                var page = await transactions.ExecuteOnceAsync((db, token) => db.QueryAsync(
                    TradeDbSql.ReadActiveDecisionRecoveryPage, [after],
                    row => (Id: row.GetGuid(0), Payload: row.GetFieldValue<byte[]>(1)), token), stoppingToken).ConfigureAwait(false);
                foreach (var row in page)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    after = row.Id;
                    var view = MessagePackBinarySerializer.Shared.Deserialize<IntrinsicTimeStrategyWorkflowView>(row.Payload);
                    if (view is { DecisionRuntimeVersion: > 0 }) await RecoverIndependentAsync(view, stoppingToken).ConfigureAwait(false);
                }
                if (page.Count < 64) startupScanComplete = true;
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested) { RecoveryUnconfirmed(logger, error); }
    }
    internal async Task ReconcileUncertainAsync(CancellationToken token)
    {
        await Parallel.ForEachAsync(resident.UncertainOutcomes(), new ParallelOptions
        { MaxDegreeOfParallelism = 4, CancellationToken = token }, async (unconfirmed, stopping) =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var rows = await transactions.ExecuteOnceAsync(async (db, ct) =>
                {
                    await db.ExecuteAsync(TradeDbSql.LockDecisionStream, [unconfirmed.Stream], ct).ConfigureAwait(false);
                    return await db.QueryAsync(TradeDbSql.ReadDecisionOutcome, [unconfirmed.View.WorkflowId.Value],
                        row => row.GetFieldValue<byte[]>(0), ct).ConfigureAwait(false);
                }, deadline.Token).ConfigureAwait(false);
                if (rows.Count == 0) { resident.ConfirmOutcome(unconfirmed.View.WorkflowId.Value); return; }
                var saved = MessagePackBinarySerializer.Shared.Deserialize<IntrinsicTimeStrategyWorkflowView>(rows[0]);
                if (saved is null) return;
                var operation = saved.Status == WorkflowStrategyMachineStatus.Started && saved.EntryCommit is null
                    ? dispatcher.InterruptAsync(saved) : dispatcher.RecoverAsync(saved);
                if (replayScheduler is not null) await operation.ConfigureAwait(false);
                else await operation.WaitAsync(deadline.Token).ConfigureAwait(false);
                resident.ConfirmOutcome(unconfirmed.View.WorkflowId.Value);
            }
            catch (Exception error) when (!stopping.IsCancellationRequested) { RecoveryUnconfirmed(logger, error); }
        }).ConfigureAwait(false);
    }
    async Task RecoverIndependentAsync(IntrinsicTimeStrategyWorkflowView view, CancellationToken token)
    {
        try
        {
            await dispatcher.RecoverAsync(view).ConfigureAwait(false);
            deferred.Remove(view.WorkflowId.Value);
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            deferred[view.WorkflowId.Value] = view;
            RecoveryUnconfirmed(logger, error);
        }
    }
    [LoggerMessage(Level = LogLevel.Warning, Message = "Workflow runtime recovery could not confirm pending outcomes.")]
    static partial void RecoveryUnconfirmed(ILogger logger, Exception error);
}
