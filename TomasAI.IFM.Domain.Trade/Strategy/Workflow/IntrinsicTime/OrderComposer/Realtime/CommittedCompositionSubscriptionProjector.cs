using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
/// <summary>Projects a delivered committed event without scanning the event store.</summary>
public sealed class CommittedCompositionSubscriptionProjector(ICommittedBusinessEventJournal journal, ICommittedBusinessSubscriptionSource source, IDurableSubscriptionIntentStore store, ILogger<CommittedCompositionSubscriptionProjector> logger, CompositionDiscoveryHandoff? handoffs = null) : ICommittedCompositionSubscriptionProjector, IDisposable
{
    int disposed;
    /// <summary>Releases the owned serialization gate after the host has stopped its workers; safe for DI aliases.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
            serial.Dispose();
    }

    readonly SemaphoreSlim serial = new(1, 1);
    public Task ProjectCommittedAsync(IEvent committedEvent, ProjectionExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(committedEvent);
        ArgumentNullException.ThrowIfNull(context);
        return ProjectCommittedAsync(committedEvent, context.EventId, context.StreamVersion > 0 ? context.StreamVersion : context.EventId, context.EventStreamId, context.CancellationToken);
    }

    async Task ProjectCommittedAsync(IEvent committedEvent, long eventId, long sourceVersion, long eventStreamId, CancellationToken cancellationToken)
    {
        await serial.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                await ApplyAsync(committedEvent, sourceVersion, eventStreamId, eventId, cancellationToken).ConfigureAwait(false);
                await journal.AcknowledgeAsync(eventId, cancellationToken).ConfigureAwait(false);
                if (handoffs is not null && committedEvent is WorkflowSubscriptionOwnershipTransferredEvent or OrderSubscriptionOwnershipTransferredEvent or FuturesPositionChangedEvent)
                {
                    await handoffs.ReconcileCurrentAsync(cancellationToken).ConfigureAwait(false);
                    await handoffs.CompletePendingAsync(cancellationToken).ConfigureAwait(false);
                }
                if (committedEvent is WorkflowStrategyStateUpdatedEvent workflow && handoffs is not null)
                    await handoffs.CompleteAsync(workflow, eventId, sourceVersion, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException error)
            {
                await journal.RejectAsync(eventId, "InvalidCommittedSource", error.Message, cancellationToken).ConfigureAwait(false);
                if (logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Error))
                    global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write40(logger, nameof(CommittedCompositionSubscriptionProjector), nameof(ProjectCommittedAsync), eventId, committedEvent.GetType().Name, error.Message);
            }
        }
        finally
        {
            serial.Release();
        }
    }

    public async Task<int> ProjectPendingAsync(CancellationToken cancellationToken)
    {
        await serial.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var rows = await journal.ReadPendingAsync(CommittedCompositionSubscriptionSource.EventNames, cancellationToken).ConfigureAwait(false);
            foreach (var row in rows)
            {
                try
                {
                    var value = row.ToDomainEvent();
                    await ApplyAsync(value, row.StreamVersion > 0 ? row.StreamVersion : row.EventVersion, row.EventStreamId, row.EventVersion, cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidDataException error)
                {
                    await journal.RejectAsync(row.EventVersion, "InvalidCommittedSource", error.Message, cancellationToken).ConfigureAwait(false);
                    if (logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Error))
                        global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write41(logger, nameof(CommittedCompositionSubscriptionProjector), nameof(ProjectPendingAsync), row.EventVersion, row.EventName, error.Message);
                    continue;
                }

                await journal.AcknowledgeAsync(row.EventVersion, cancellationToken).ConfigureAwait(false);
            }

            return rows.Count;
        }
        finally
        {
            serial.Release();
        }
    }

    async Task ApplyAsync(IEvent committedEvent, long sourceVersion, long eventStreamId, long eventLogId, CancellationToken cancellationToken)
    {
        // Acquire the position before relinquishing its working order, including after a partial/crashed retry.
        if (committedEvent is WorkflowStrategyStateUpdatedEvent or WorkflowSubscriptionOwnershipTransferredEvent)
        {
            await ApplyKindAsync(committedEvent, BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow, sourceVersion, eventStreamId, eventLogId, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (committedEvent is OrderExecutionChangedEvent or OrderSubscriptionOwnershipTransferredEvent)
        {
            await ApplyKindAsync(committedEvent, BusinessSubscriptionSourceKind.TradeOrder, sourceVersion, eventStreamId, eventLogId, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (committedEvent is FuturesPositionChangedEvent)
        {
            await ApplyKindAsync(committedEvent, BusinessSubscriptionSourceKind.TradePosition, sourceVersion, eventStreamId, eventLogId, cancellationToken).ConfigureAwait(false);
            return;
        }
        await ApplyKindAsync(committedEvent, BusinessSubscriptionSourceKind.TradePosition, sourceVersion, eventStreamId, eventLogId, cancellationToken).ConfigureAwait(false);
        await ApplyKindAsync(committedEvent, BusinessSubscriptionSourceKind.TradeOrder, sourceVersion, eventStreamId, eventLogId, cancellationToken).ConfigureAwait(false);
    }

    async Task ApplyKindAsync(IEvent committedEvent, BusinessSubscriptionSourceKind kind, long sourceVersion, long eventStreamId, long eventLogId, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt <= 3; attempt++)
        {
            var fact = await source.ReadCommittedAsync(committedEvent, kind, sourceVersion, eventStreamId, eventLogId, cancellationToken).ConfigureAwait(false);
            if (fact is null && committedEvent is OrderExecutionChangedEvent or FuturesPositionChangedEvent) return;
            if (fact is null) throw new InvalidDataException("Committed source is unavailable.");
            // Old workflows/trades without composition ownership must not exhaust the bounded authority store.
            if (fact.Status == DurableAuthorityStatus.Unknown && !(await store.ReadAsync(fact.Scope, fact.Dataset, cancellationToken).ConfigureAwait(false)).Authorities.Any(x => string.Equals(x.SourceId, fact.SourceId, StringComparison.Ordinal)))
                return;
            var result = await store.ApplyAsync(fact, cancellationToken).ConfigureAwait(false);
            if (result.Code is DurableIntentResultCode.Committed or DurableIntentResultCode.AlreadyApplied or DurableIntentResultCode.StaleAuthority)
                return;
            if (result.Code != DurableIntentResultCode.RevisionConflict || attempt >= 3)
                throw new InvalidDataException("Business source projection rejected: " + result.Code);
        }
    }
}
