using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.ViewModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
/// <summary>Reloads genuine committed domain events; callers cannot supply ownership claims or selected legs.</summary>
public sealed class CommittedCompositionSubscriptionSource(IEventSourceActorDbContext events, ICommittedBusinessEventJournal journal, IDurableSubscriptionIntentStore intent, ICompositionRoutePlanStore plans, string authorityScope = "IFM", ICanonicalSubscriptionOwnershipVerifier? canonical = null,
    IEsDailyExecutionSubscriptionOwner? singleActor = null) : ICommittedBusinessSubscriptionSource
{
    public static readonly string[] TradeSnapshotNames = [nameof(OptionTradeOrderPlacedEvent), nameof(OptionTradeToOpenEvent), nameof(OptionTradeToCloseEvent), nameof(OptionTradeSnapshotEvent)];
    public static readonly string[] EventNames = [nameof(WorkflowStrategyStateUpdatedEvent), nameof(WorkflowSubscriptionOwnershipTransferredEvent), nameof(OrderSubscriptionOwnershipTransferredEvent), nameof(OrderExecutionChangedEvent), nameof(FuturesPositionChangedEvent), ..TradeSnapshotNames, nameof(OptionTradePositionOpenedEvent), nameof(OptionTradePositionClosedEvent), nameof(OptionTradeDeletedEvent)];
    public async Task<DurableAuthorityMutation?> ReadAsync(BusinessSubscriptionSourceReference source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.EventLogId <= 0)
            throw new ArgumentException("Committed event-log identity is required.",nameof(source));
        var row = await events.GetEventLogByEventIdAsync(source.EventLogId, cancellationToken).ConfigureAwait(false);
        if (row is null)
            return null;
        var value = row.ToDomainEvent();
        var version = row.StreamVersion > 0 ? row.StreamVersion : row.EventVersion;
        if (value.Id != source.EventId || version != source.Version || !EventNames.Contains(row.EventName))
            throw new InvalidDataException("Source reference differs from the committed event.");
        return await ReadCommittedAsync(value, source.Kind, version, row.EventStreamId, row.EventVersion, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DurableAuthorityMutation?> ReadCommittedAsync(IEvent source, BusinessSubscriptionSourceKind kind, long sourceVersion, long eventStreamId, long eventLogId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceVersion);
        if (!EventNames.Contains(source.GetType().Name))
            throw new InvalidDataException("The committed event type cannot authorize a business subscription.");
        CompositionContractSelection? selected = null;
        DurableAuthorityStatus status;
        string entity;
        if (source is WorkflowSubscriptionOwnershipTransferredEvent workflowTransfer)
        {
            if (kind != BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow) throw new InvalidDataException("Workflow transfer kind differs.");
            var approved = await Canonical.VerifyAsync(workflowTransfer.Proof, true, cancellationToken).ConfigureAwait(false);
            if (workflowTransfer.WorkflowId != approved.WorkflowId || workflowTransfer.EntityId != approved.EntityId)
                throw new InvalidDataException("Workflow transfer is not owned by the original workflow.");
            entity = workflowTransfer.WorkflowId.ToString();
            status = DurableAuthorityStatus.Terminal;
        }
        else if (source is OrderSubscriptionOwnershipTransferredEvent orderTransfer)
        {
            if (kind != BusinessSubscriptionSourceKind.TradeOrder || orderTransfer.EntityId != orderTransfer.Proof.ExecutionId || orderTransfer.Proof.PositionId == Guid.Empty)
                throw new InvalidDataException("Order transfer kind or execution differs.");
            await Canonical.VerifyAsync(orderTransfer.Proof, true, cancellationToken).ConfigureAwait(false);
            entity = orderTransfer.EntityId.Format();
            status = DurableAuthorityStatus.Terminal;
        }
        else if (source is OrderExecutionChangedEvent execution)
        {
            if (kind != BusinessSubscriptionSourceKind.TradeOrder) return null;
            if (await Canonical.VerifyExecutionDispositionAsync(execution, eventLogId, cancellationToken).ConfigureAwait(false)) return null;
            var proof = await Canonical.CreateProofAsync(source, eventLogId, cancellationToken).ConfigureAwait(false);
            if (proof is null) return null;
            // Filled execution is not position-acquisition evidence. Its earlier working authority remains until the position marker.
            if (execution.OrderExecutionDefinition.Fills.Length > 0 && execution.OrderExecutionDefinition.Status is OrderExecutionStatus.Filled or OrderExecutionStatus.Cancelled)
                return null;
            var approved = await Canonical.VerifyAsync(proof, false, cancellationToken).ConfigureAwait(false);
            entity = execution.EntityId.Format();
            selected = approved.State.CompositionContracts;
            status = execution.OrderExecutionDefinition.Status is OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected
                ? DurableAuthorityStatus.Terminal : DurableAuthorityStatus.Active;
        }
        else if (source is FuturesPositionChangedEvent position)
        {
            if (kind != BusinessSubscriptionSourceKind.TradePosition) return null;
            var proof = await Canonical.CreateProofAsync(source, eventLogId, cancellationToken).ConfigureAwait(false);
            if (proof is null) return null;
            var approved = await Canonical.VerifyAsync(proof, false, cancellationToken).ConfigureAwait(false);
            entity = position.EntityId.Format();
            selected = approved.State.CompositionContracts;
            status = position.State.IsOpen ? DurableAuthorityStatus.Active : DurableAuthorityStatus.Terminal;
        }
        else if (source is WorkflowStrategyStateUpdatedEvent workflow)
        {
            if (workflow.State.WorkflowId != workflow.WorkflowId || workflow.State.WorkflowRevision != workflow.WorkflowRevision || workflow.State.EntityId != workflow.EntityId || workflow.WorkflowId.Value == Guid.Empty)
                throw new InvalidDataException("Committed workflow snapshot identity is inconsistent.");
            if (kind != BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow)
                throw new InvalidDataException("Workflow event cannot authorize an order or position.");
            entity = workflow.WorkflowId.ToString();
            selected = workflow.State.CompositionContracts;
            status = workflow.State.Status switch
            {
                WorkflowStrategyMachineStatus.Completed when workflow.State.ExecutionGrantId != Guid.Empty
                    && workflow.State.Outcome == StrategyWorkflowOutcome.Completed
                    && singleActor is not null && await singleActor.VerifyAsync(workflow,cancellationToken).ConfigureAwait(false) => DurableAuthorityStatus.Terminal,
                WorkflowStrategyMachineStatus.Failed or WorkflowStrategyMachineStatus.Cancelled or WorkflowStrategyMachineStatus.TimedOut => DurableAuthorityStatus.Terminal,
                WorkflowStrategyMachineStatus.Started when selected is not null => DurableAuthorityStatus.Active,
                WorkflowStrategyMachineStatus.Completed when workflow.State.Outcome == StrategyWorkflowOutcome.NoTrade => DurableAuthorityStatus.Terminal,
                // Completion alone is not proof that an order owns the contracts. Retain until a committed transfer/terminal fact.
                _ => DurableAuthorityStatus.Unknown
            };
        }
        else
        {
            if (kind == BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow)
                throw new InvalidDataException("Trade event cannot authorize a workflow.");
            entity = source.Subject.EntityId;
            var trade = TradeSnapshot(source);
            if (trade is null && source is not OptionTradeDeletedEvent)
            {
                var prior = await journal.ReadPriorAsync(eventStreamId, eventLogId, TradeSnapshotNames, cancellationToken).ConfigureAwait(false);
                trade = prior is null ? null : TradeSnapshot(prior.ToDomainEvent());
            }

            selected = trade?.CompositionContracts;
            if (selected is not null && (!string.Equals(trade!.EntityId.Format(), entity, StringComparison.Ordinal) || trade.OptionLegs is null || !trade.OptionLegs.Select(x => x.ContractId).Order(StringComparer.Ordinal).SequenceEqual(selected.ContractIds.Order(StringComparer.Ordinal),StringComparer.Ordinal)))
                throw new InvalidDataException("Committed trade legs differ from the selected contract set.");
            status = kind == BusinessSubscriptionSourceKind.TradePosition ? source switch
            {
                OptionTradePositionOpenedEvent opened when opened.TradePositionState == TradePositionState.Opened => DurableAuthorityStatus.Active,
                OptionTradePositionClosedEvent closed when closed.TradePositionState == TradePositionState.Closed => DurableAuthorityStatus.Terminal,
                OptionTradeDeletedEvent => DurableAuthorityStatus.Unknown, // Deleting UI data is not proof a position was closed.
                _ => DurableAuthorityStatus.Unknown
            } : source switch
            {
                OptionTradePositionOpenedEvent => DurableAuthorityStatus.Terminal, // Position acquisition projects first.
                OptionTradePositionClosedEvent => DurableAuthorityStatus.Unknown, // Prior metadata cannot resurrect an old working order.
                OptionTradeDeletedEvent => DurableAuthorityStatus.Unknown,
                _ when trade?.TradeState == TradeState.OrderCancelled => DurableAuthorityStatus.Terminal,
                _ when trade?.TradeState is TradeState.OrderPlaced or TradeState.OrderSubmitted or TradeState.OrderPartiallyFilled or TradeState.TradeToOpen or TradeState.TradeToClose => DurableAuthorityStatus.Active,
                _ => DurableAuthorityStatus.Unknown
            };
        }

        if (status == DurableAuthorityStatus.Active && selected is null)
            status = DurableAuthorityStatus.Unknown;
        var purpose = kind switch
        {
            BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow => SubscriptionLeasePurpose.Strategy,
            BusinessSubscriptionSourceKind.TradeOrder => SubscriptionLeasePurpose.WorkingOrder,
            _ => SubscriptionLeasePurpose.Position
        };
        var sourceId = kind + ":" + entity;
        var owner = new DurableSubscriptionOwner(kind.ToString(), entity, "SelectedContracts");
        var current = await intent.ReadAsync(authorityScope, "GLBX.MDP3", cancellationToken).ConfigureAwait(false);
        var old = current.Authorities.SingleOrDefault(x => string.Equals(x.SourceId, sourceId, StringComparison.Ordinal));
        if (source is WorkflowStrategyStateUpdatedEvent later && status == DurableAuthorityStatus.Unknown && selected is not null && canonical is not null)
        {
            var markerRow = await canonical.ReadWorkflowMarkerAsync(later.EntityId, later.WorkflowId, cancellationToken).ConfigureAwait(false);
            if (markerRow is not null && markerRow.EventVersion < eventLogId && markerRow.ToDomainEvent() is WorkflowSubscriptionOwnershipTransferredEvent marker)
            {
                var authorized = await canonical.VerifyAsync(marker.Proof, true, cancellationToken).ConfigureAwait(false);
                if (authorized.EntityId != later.EntityId || authorized.WorkflowId != later.WorkflowId ||
                    authorized.State.CompositionContracts is not { } original || original.PricingPlanId != selected.PricingPlanId ||
                    !original.ContractIds.SequenceEqual(selected.ContractIds, StringComparer.Ordinal))
                    throw new InvalidDataException("Later workflow snapshot differs from its authenticated transferred contract set.");
                status = DurableAuthorityStatus.Terminal;
            }
        }

        if (kind == BusinessSubscriptionSourceKind.TradeOrder && source is OptionTradePositionOpenedEvent && (selected is null || !current.Authorities.Where(x => string.Equals(x.Owner.WorkflowType, BusinessSubscriptionSourceKind.TradePosition.ToString(), StringComparison.Ordinal) && string.Equals(x.Owner.WorkflowId, entity, StringComparison.Ordinal) && x.Status == DurableAuthorityStatus.Active).SelectMany(x => x.Leases).Select(x => x.Ticker.ContractId).ToHashSet(StringComparer.Ordinal).IsSupersetOf(selected.ContractIds)))
            status = DurableAuthorityStatus.Unknown;
        var adds = new List<DurableSubscriptionLease>();
        if (status == DurableAuthorityStatus.Active)
        {
            selected!.Validate();
            var plan = await plans.ReadAsync(selected.PricingPlanId, cancellationToken).ConfigureAwait(false) ?? throw new InvalidDataException("Committed selection references an unavailable route plan.");
            plan.Validate();
            foreach (var contract in selected.ContractIds.Order(StringComparer.Ordinal))
            {
                var option = plan.Options.SingleOrDefault(x => string.Equals(x.ContractId, contract, StringComparison.Ordinal));
                var future = plan.Futures.SingleOrDefault(x => string.Equals(x.ContractId, contract, StringComparison.Ordinal));
                if (option is null && future is null)
                    throw new InvalidDataException("Selected leg is outside the committed plan.");
                var ticker = new DurableSubscriptionTicker("Databento", plan.Dataset, contract, "mbp-1", option is null ? SubscriptionAssetKind.Futures : SubscriptionAssetKind.FuturesOption, option?.Definition.Underlying, plan.PlanId);
                adds.Add(old?.Leases.SingleOrDefault(x => x.Purpose == purpose && x.Ticker == ticker) ?? new(Identity(sourceId + ":" + source.Id + ":" + contract), 1, purpose, ticker));
            }
        }

        // Granted workflow snapshots arrive through both volatile and durable contexts; use their original global IDs
        // consistently so terminal acceptance cannot appear older than Started. Legacy canonical transfers retain stream versions.
        var authorityVersion=source is WorkflowStrategyStateUpdatedEvent { State.ExecutionGrantId:var grantId } && grantId!=Guid.Empty
            ? eventLogId : sourceVersion;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(authorityVersion);
        return DurableSubscriptionContract.Freeze(new DurableAuthorityMutation(authorityScope, "GLBX.MDP3", Identity(sourceId + ":" + source.Id + ":" + current.Revision), source.Id, current.Revision, sourceId, authorityVersion, source.Id, owner, status, "Committed" + status, adds, [], CompleteSourceSnapshot: true));
    }

    ICanonicalSubscriptionOwnershipVerifier Canonical => canonical ?? throw new InvalidOperationException("Canonical subscription ownership verifier is required.");

    public static BusinessSubscriptionSourceReference Reference(EventLogReadModel row, BusinessSubscriptionSourceKind kind)
    {
        ArgumentNullException.ThrowIfNull(row);
        var value = row.ToDomainEvent();
        return new(kind, value is WorkflowStrategyStateUpdatedEvent workflow ? workflow.WorkflowId.ToString() : value is WorkflowSubscriptionOwnershipTransferredEvent transferred ? transferred.WorkflowId.ToString() : value.Subject.EntityId, row.StreamVersion > 0 ? row.StreamVersion : row.EventVersion, value.Id, row.EventVersion);
    }

    static OptionTradeReadModel? TradeSnapshot(IEvent value) => value switch
    {
        OptionTradeOrderPlacedEvent placed => placed.OptionTrade,
        OptionTradeToOpenEvent opened => opened.OptionTrade,
        OptionTradeToCloseEvent closed => closed.OptionTrade,
        OptionTradeSnapshotEvent snapshot => snapshot.OptionTrade,
        _ => null
    };
    static Guid Identity(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
}
