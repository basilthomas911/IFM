using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Projection;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Shared.Order;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

/// <summary>Owning authentication boundary used by committed subscription projection.</summary>
public interface ICanonicalSubscriptionOwnershipVerifier
{
    Task<CanonicalSubscriptionHandoffProof?> CreateProofAsync(IEvent canonical, long eventLogId, CancellationToken token = default);
    Task<WorkflowStrategyStateUpdatedEvent> VerifyAsync(CanonicalSubscriptionHandoffProof proof, bool requireDurableTarget, CancellationToken token = default);
    Task<EventLogReadModel?> ReadWorkflowMarkerAsync(IntrinsicTimeStrategyWorkflowEntityId entity, StrategyWorkflowId workflow, CancellationToken token);
    Task<bool> VerifyExecutionDispositionAsync(OrderExecutionChangedEvent source, long eventLogId, CancellationToken token);
}

/// <summary>Authenticates ownership transfers against original committed facts, never caller supplied lifecycle claims.</summary>
public sealed partial class CanonicalSubscriptionOwnershipVerifier(IEventSourceActorDbContext events,
    IDbContextFactory db, StrategyExecutionHandoffReadStore handoffs, IDurableSubscriptionIntentStore subscriptions) : ICanonicalSubscriptionOwnershipVerifier
{
    public static Guid WorkflowCommandId(StrategyWorkflowId workflow) => TradeHandoffIdentity.Create("canonical-workflow-subscription-transfer-v1", workflow.ToString());
    public static Guid OrderCommandId(OrderExecutionId execution) => TradeHandoffIdentity.Create("canonical-order-subscription-transfer-v1", execution.Format());

    public Task<EventLogReadModel> ReadOrderCreationAsync(OrderExecutionId id, CancellationToken token)
        => ReadCreationAsync(new(ActorType.Command, TransferOrderSubscriptionOwnershipCommand.Actor, "Start", id.Format()),
            value => value is OrderExecutionChangedEvent changed && changed.EntityId == id, token);

    public Task<EventLogReadModel> ReadPositionCreationAsync(StrategyPositionId id, CancellationToken token)
        => ReadCreationAsync(new(ActorType.Command, FuturesPositionActorNames.Command, "Create", id.Format()),
            value => value is FuturesPositionChangedEvent changed && changed.EntityId == id, token);

    async Task<EventLogReadModel> ReadCreationAsync(ActorSubject subject, Func<IEvent, bool> owns, CancellationToken token)
    {
        var rows = await events.FindAggregateEventsAsync(subject.StreamId, null, token).ConfigureAwait(false);
        if (rows.Count != 1 || rows[0].StreamVersion != 1 || !owns(rows[0].ToDomainEvent()))
            throw new InvalidDataException("Canonical ownership stream has no exact supported creation event.");
        var row = await events.GetEventLogByEventIdAsync(rows[0].EventVersion, token).ConfigureAwait(false);
        return row is { StreamVersion: 1 } && owns(row.ToDomainEvent()) ? row :
            throw new InvalidDataException("Canonical ownership creation row is unavailable or foreign.");
    }

    public async Task<EventLogReadModel?> ReadWorkflowMarkerAsync(IntrinsicTimeStrategyWorkflowEntityId entity, StrategyWorkflowId workflow, CancellationToken token)
    {
        var subject = new ActorSubject(ActorType.Command, TransferWorkflowSubscriptionOwnershipCommand.Actor, TransferWorkflowSubscriptionOwnershipCommand.Verb, entity.Format());
        var rows = await events.FindAggregateEventsAsync(subject.StreamId, WorkflowCommandId(workflow), token).ConfigureAwait(false);
        var marker = rows.SingleOrDefault(value => value.ToDomainEvent() is WorkflowSubscriptionOwnershipTransferredEvent changed && changed.WorkflowId == workflow && changed.EntityId == entity);
        return marker is null ? null : await events.GetEventLogByEventIdAsync(marker.EventVersion, token).ConfigureAwait(false);
    }

    public async Task<EventLogReadModel?> ReadOrderMarkerAsync(OrderExecutionId execution, CancellationToken token)
    {
        var subject = new ActorSubject(ActorType.Command, TransferOrderSubscriptionOwnershipCommand.Actor, TransferOrderSubscriptionOwnershipCommand.Verb, execution.Format());
        var rows = await events.FindAggregateEventsAsync(subject.StreamId, OrderCommandId(execution), token).ConfigureAwait(false);
        var marker = rows.SingleOrDefault(value => value.ToDomainEvent() is OrderSubscriptionOwnershipTransferredEvent changed && changed.EntityId == execution);
        return marker is null ? null : await events.GetEventLogByEventIdAsync(marker.EventVersion, token).ConfigureAwait(false);
    }

    public async Task<bool> IsTerminalAsync(string sourceId, CancellationToken token)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var current = await subscriptions.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false);
            if (current.Authorities.SingleOrDefault(value => value.SourceId == sourceId) is { } owner)
                return owner.Status == DurableAuthorityStatus.Terminal;
            try { return await ReadTerminalFloorAsync(current, sourceId, token).ConfigureAwait(false) is not null; }
            catch (SnapshotChangedException) { }
        }
        throw new IOException("Canonical ownership snapshot changed during three bounded retirement reads.");
    }

    async Task<DurableCompactionProof?> ReadTerminalFloorAsync(DurableSubscriptionSnapshot current, string sourceId, CancellationToken token)
    {
        var colon = sourceId.IndexOf(':');
        IReadOnlyList<DurableCompactionProof> proofs;
        try
        {
            proofs = await subscriptions.ReadCompactionProofsAsync("IFM", "GLBX.MDP3", current.Revision,
                [new(sourceId, new(sourceId[..colon], sourceId[(colon + 1)..], "SelectedContracts"))], token).ConfigureAwait(false);
        }
        catch (InvalidDataException) { return null; } // No owning terminal floor is absence, never permission to release.
        catch (InvalidOperationException error) when (error.Message == "Committed source was superseded by a newer handoff")
        {
            var latest = await subscriptions.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false);
            if (latest.Revision != current.Revision) throw new SnapshotChangedException();
            return null; // At the same revision there is genuinely no exact retired-owner proof.
        }
        return proofs.SingleOrDefault(value => value.SourceId == sourceId && value.SourceVersion > 0 &&
            value.SourceEventId != Guid.Empty && value.FactDigest.Length == 64 && value.FactDigest.All(Uri.IsHexDigit));
    }
    public async Task<CanonicalSubscriptionHandoffProof?> CreateProofAsync(IEvent canonical, long eventLogId, CancellationToken token = default)
    {
        OrderExecutionId id;
        StrategyPositionSnapshot? snapshot = null;
        if (canonical is OrderExecutionChangedEvent execution)
        {
            if (!CanonicalSubscriptionOwnershipBridge.IsSelected(execution))
                return null;
            id = execution.EntityId;
        }
        else if (canonical is FuturesPositionChangedEvent position && position.HistoricalEndOfDay is null && position.State.DailyFuturesEntry?.EsDaily is not null)
        {
            snapshot = position.State;
            var trade = await db.TradeDb.GetEstablishedTradeAsync(snapshot.Id.Trade, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("Canonical subscription position has no established trade.");
            id = new(new(snapshot.Id.Trade.PortfolioId, snapshot.Id.Trade.FundId, snapshot.Id.Trade.OrderId), trade.ExecutionAttemptId);
        }
        else return null;
        var handoff = await handoffs.ReadAsync(id, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("Canonical subscription source has no durable opening handoff.");
        var authorization = await handoffs.ReadAuthorizationAsync(handoff.Authorization, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("Canonical subscription source authorization is unavailable.");
        if (authorization.ToDomainEvent() is not WorkflowStrategyStateUpdatedEvent { State.DailyFuturesEntry.EsDaily: not null }) return null;
        return new() { AuthorizationEventLogId = authorization.EventVersion, AuthorizationEventId = handoff.Authorization.Id,
            CanonicalEventLogId = eventLogId, CanonicalEventId = canonical.Id, ExecutionId = id,
            PositionId = snapshot?.Id.PositionId ?? Guid.Empty, PositionRouteGeneration = snapshot?.RouteGeneration ?? 0,
            PositionSequence = snapshot?.PositionSequence ?? 0 };
    }

    public async Task<WorkflowStrategyStateUpdatedEvent> VerifyAsync(CanonicalSubscriptionHandoffProof proof, bool requireDurableTarget,
        CancellationToken token = default)
    {
        if (proof.Version != 1 || !proof.ExecutionId.IsValid || proof.AuthorizationEventLogId <= 0 ||
            proof.CanonicalEventLogId <= 0 || proof.AuthorizationEventId == Guid.Empty || proof.CanonicalEventId == Guid.Empty)
            throw new InvalidDataException("Canonical subscription handoff proof is unsupported or incomplete.");
        var authorizationRow = await events.GetEventLogByEventIdAsync(proof.AuthorizationEventLogId, token).ConfigureAwait(false);
        if (authorizationRow?.ToDomainEvent() is not WorkflowStrategyStateUpdatedEvent authorization || authorization.Id != proof.AuthorizationEventId)
            throw new InvalidDataException("Canonical subscription authorization is not a committed workflow event.");
        var handoff = await handoffs.ReadAsync(proof.ExecutionId, token).ConfigureAwait(false);
        if (handoff is null || handoff.Authorization.Id != authorization.Id || handoff.Authorization.WorkflowId != authorization.WorkflowId ||
            handoff.Authorization.CommandId != authorization.CommandId || !await handoffs.VerifyAuthorizationAsync(handoff, token).ConfigureAwait(false))
            throw new InvalidDataException("Canonical subscription handoff differs from its frozen authorization.");
        var row = await events.GetEventLogByEventIdAsync(proof.CanonicalEventLogId, token).ConfigureAwait(false);
        var canonical = row?.ToDomainEvent();
        if (canonical?.Id != proof.CanonicalEventId || row!.StreamVersion <= 0)
            throw new InvalidDataException("Canonical ownership event identity differs from the committed row.");
        var selection = authorization.State.CompositionContracts ?? throw new InvalidDataException("Authorization has no selected subscription contracts.");
        selection.Validate();
        if (authorization.State.DailyFuturesEntry?.EsDaily is null || selection.ContractIds.Length != 1 ||
            handoff.Order.Components.Length != 1 || handoff.Order.Components[0].StrategyKind != TradeStrategyKind.FuturesOutright ||
            handoff.Order.Components[0].Legs.Length != 1 || handoff.Order.Components[0].Legs[0].ContractId != selection.ContractIds.Single())
            throw new InvalidDataException("Canonical ownership transfer requires the exact single-contract ES/Daily authorization.");
        string target;
        long version;
        bool terminal;
        if (canonical is OrderExecutionChangedEvent execution && proof.PositionId == Guid.Empty)
        {
            if (proof.PositionRouteGeneration != 0 || proof.PositionSequence != 0 || execution.EntityId != proof.ExecutionId ||
                execution.VerifiedPriceCorrectionId != Guid.Empty || execution.OrderExecutionDefinition.Id != proof.ExecutionId ||
                !MatchesBoundOrder(handoff, execution.OrderExecutionDefinition))
                throw new InvalidDataException("Canonical execution does not match the accepted opening order.");
            var bindingId = TradeHandoffIdentity.Create("strategy-opening", proof.ExecutionId.Format(), "bind");
            var bindingSubject = new ActorSubject(ActorType.Command, TradeOrderActorNames.Command, BindTradeOrderExecutionCommand.Verb, handoff.Order.Id.Format());
            var bindings = await events.FindAggregateEventsAsync(bindingSubject.StreamId, bindingId, token).ConfigureAwait(false);
            if (bindings.Count != 1 || bindings[0].EventVersion >= proof.CanonicalEventLogId ||
                bindings[0].ToDomainEvent() is not TradeOrderChangedEvent binding || binding.EntityId != handoff.Order.Id ||
                binding.ExecutionAttemptId != proof.ExecutionId.ExecutionAttemptId || binding.ExecutionChannel != execution.OrderExecutionDefinition.Channel ||
                binding.ReceivedOn.Kind != DateTimeKind.Utc || execution.OrderExecutionDefinition.StartedAtUtc != binding.ReceivedOn ||
                FinancialCanonicalHash.Compute(binding.TradeOrderDefinition) != FinancialCanonicalHash.Compute(execution.OrderExecutionDefinition.Order))
                throw new InvalidDataException("Canonical execution lacks its exact committed order-binding event.");
            terminal = execution.OrderExecutionDefinition.Status is OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected &&
                execution.OrderExecutionDefinition.Fills.Length == 0;
            if (!terminal && execution.OrderExecutionDefinition.Status is not (OrderExecutionStatus.Pending or OrderExecutionStatus.Submitted or OrderExecutionStatus.PartiallyFilled))
                throw new InvalidDataException("Filled execution must transfer to its committed position, not infer position acquisition.");
            target = BusinessSubscriptionSourceKind.TradeOrder + ":" + proof.ExecutionId.Format();
            version = row!.StreamVersion;
        }
        else if (canonical is FuturesPositionChangedEvent position && proof.PositionId != Guid.Empty)
        {
            var snapshot = position.PositionSnapshot;
            var trade = await db.TradeDb.GetEstablishedTradeAsync(snapshot.Id.Trade, token).ConfigureAwait(false);
            var component = handoff.Order.Components.Single();
            if (position.HistoricalEndOfDay is not null || position.EntityId != snapshot.Id || snapshot.Id.PositionId != proof.PositionId ||
                snapshot.RouteGeneration != proof.PositionRouteGeneration || snapshot.PositionSequence != proof.PositionSequence ||
                snapshot.RouteGeneration <= 0 || snapshot.PositionSequence <= 0 || trade is null ||
                trade.ExecutionAttemptId != proof.ExecutionId.ExecutionAttemptId || trade.SourceComponentId != component.ComponentId ||
                snapshot.Id.Trade != new TradeEntityId(handoff.Order.Id.PortfolioId, handoff.Order.Id.FundId, handoff.Order.Id.OrderId, component.ReservedTradeId) ||
                snapshot.StrategyKind != TradeStrategyKind.FuturesOutright ||
                snapshot.IsOpen && (snapshot.Legs.Length != 1 || snapshot.Legs[0].ContractId != selection.ContractIds.Single()))
                throw new InvalidDataException("Canonical position does not match the accepted execution component and committed position version.");
            target = BusinessSubscriptionSourceKind.TradePosition + ":" + snapshot.Id.Format();
            version = row!.StreamVersion;
            terminal = !snapshot.IsOpen;
        }
        else throw new InvalidDataException("Canonical ownership proof references an unsupported event or target.");
        if (requireDurableTarget)
        {
          for (var attempt = 0; attempt < 3; attempt++)
          {
            var current = await subscriptions.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false);
            var owner = current.Authorities.SingleOrDefault(value => value.SourceId == target);
            if (owner is null)
            {
                DurableCompactionProof? floor;
                try { floor = await ReadTerminalFloorAsync(current, target, token).ConfigureAwait(false); }
                catch (SnapshotChangedException) { continue; }
                if (floor is null || floor.SourceVersion < version) throw new InvalidDataException("Canonical ownership target has no authenticated terminal compaction floor.");
                return authorization;
            }
            if (owner.SourceVersion < version || owner.Status == DurableAuthorityStatus.Unknown ||
                owner.SourceVersion == version && owner.Status != (terminal ? DurableAuthorityStatus.Terminal : DurableAuthorityStatus.Active) ||
                owner.Status == DurableAuthorityStatus.Active && (owner.Leases.Count != 1 || !owner.Leases.All(lease =>
                    lease.Ticker.ContractId == selection.ContractIds.Single() && lease.Ticker.PricingPlanId == selection.PricingPlanId &&
                    lease.Ticker.Dataset == "GLBX.MDP3" && lease.Ticker.Schema == "mbp-1" &&
                    lease.Ticker.ProviderScope == "Databento" && lease.Ticker.AssetKind == TomasAI.IFM.Application.MarketData.Contracts.SubscriptionAssetKind.Futures)))
                throw new InvalidDataException("Canonical ownership target is not durably acquired with identical native coverage.");
            return authorization;
          }
          throw new IOException("Canonical ownership target changed during three bounded acquisition reads.");
        }
        return authorization;
    }

    /// <summary>The owning Bind operation changes only status and the three binding fields; revision and every immutable field stay exact.</summary>
    internal static bool MatchesBoundOrder(StrategyExecutionHandoffDefinition accepted, OrderExecutionDefinition execution)
    {
        var order = execution.Order;
        var at = accepted.ExecutionRequestedAtUtc ?? accepted.Authorization.UpdatedAtUtc;
        return accepted.Order.Status == TradeOrderStatus.Approved && accepted.Order.BoundExecutionAttemptId is null &&
            accepted.Order.BoundExecutionChannel is null && accepted.Order.ExecutionBoundAtUtc is null &&
            at.Kind == DateTimeKind.Utc && execution.StartedAtUtc.Kind == DateTimeKind.Utc && execution.StartedAtUtc >= at && order.Status == TradeOrderStatus.Executing &&
            order.ExecutionBoundAtUtc == at && order.BoundExecutionAttemptId == accepted.Id.ExecutionAttemptId &&
            order.BoundExecutionChannel == execution.Channel && execution.OrderRevision == accepted.Order.Revision &&
            order.Revision == accepted.Order.Revision && execution.Id == accepted.Id &&
            FinancialCanonicalHash.Compute(execution.Components) == FinancialCanonicalHash.Compute(order.Components) &&
            FinancialCanonicalHash.Compute(order with { Status = accepted.Order.Status, BoundExecutionAttemptId = null,
                BoundExecutionChannel = null, ExecutionBoundAtUtc = null }) == FinancialCanonicalHash.Compute(accepted.Order);
    }

    sealed class SnapshotChangedException : IOException { }
}
