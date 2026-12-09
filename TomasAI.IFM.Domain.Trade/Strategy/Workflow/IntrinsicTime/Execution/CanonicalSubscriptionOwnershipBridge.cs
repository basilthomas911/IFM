using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Projection;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

/// <summary>Canonical post-commit acquire-before-release coordinator. Never runs from the workflow mailbox.</summary>
public sealed class CanonicalSubscriptionOwnershipBridge(CanonicalSubscriptionOwnershipVerifier verifier,
    ICommittedCompositionSubscriptionProjector projection, IDurableSubscriptionIntentStore store, IActorSupervisor supervisor, TimeProvider clock,
    ICommittedBusinessEventJournal journal, StrategyExecutionHandoffReadStore handoffs, IDbContextFactory databases,
    TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.CompositionDiscoveryHandoff discovery)
{
    /// <summary>Restricts the additive bridge to the existing frozen ES/Daily execution boundary.</summary>
    public static bool IsSelected(OrderExecutionChangedEvent source)
    {
        var order = source.OrderExecutionDefinition.Order;
        if (order.StrategyWorkflowId is null || order.DecisionEvidence is not { IsValid: true } evidence ||
            evidence.Source != typeof(Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteOrderCompositionPipelineCommand).FullName)
            return false;
        return evidence.Read<Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteOrderCompositionPipelineCommand>()
            .WorkflowView.DailyFuturesEntry?.EsDaily is not null;
    }

    public async Task ProjectAsync(IEvent canonical, ProjectionExecutionContext context)
    {
        if (canonical is OrderExecutionChangedEvent disposition &&
            await verifier.VerifyExecutionDispositionAsync(disposition, context.EventId, context.CancellationToken).ConfigureAwait(false))
        {
            // Authentication above proves existing position coverage. The source mapper returns no authority,
            // while the owning projector records the normal durable receipt without resurrecting a working lease.
            await projection.ProjectCommittedAsync(canonical, context).ConfigureAwait(false);
            return;
        }
        var proof = await verifier.CreateProofAsync(canonical, context.EventId, context.CancellationToken).ConfigureAwait(false);
        if (proof is null) return;
        // A filled order cannot establish position ownership. Its position command will deliver the actual committed target.
        if (canonical is OrderExecutionChangedEvent execution && execution.OrderExecutionDefinition.Fills.Length != 0 &&
            execution.OrderExecutionDefinition.Status is OrderExecutionStatus.Filled or OrderExecutionStatus.Cancelled) return;
        await projection.ProjectCommittedAsync(canonical, context).ConfigureAwait(false);
        var authorization = await verifier.VerifyAsync(proof, true, context.CancellationToken).ConfigureAwait(false);
        if (canonical is FuturesPositionChangedEvent)
        {
            var orderSource = BusinessSubscriptionSourceKind.TradeOrder + ":" + proof.ExecutionId.Format();
            if (!await verifier.IsTerminalAsync(orderSource, context.CancellationToken).ConfigureAwait(false) &&
                await verifier.ReadOrderMarkerAsync(proof.ExecutionId, context.CancellationToken).ConfigureAwait(false) is null)
            {
                var creation = await verifier.ReadPositionCreationAsync(((FuturesPositionChangedEvent)canonical).EntityId, context.CancellationToken).ConfigureAwait(false);
                var stableProof = await verifier.CreateProofAsync(creation.ToDomainEvent(), creation.EventVersion, context.CancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("Canonical position creation has no ES/Daily authorization.");
                await verifier.VerifyAsync(stableProof, true, context.CancellationToken).ConfigureAwait(false);
                var id = CanonicalSubscriptionOwnershipVerifier.OrderCommandId(proof.ExecutionId);
                var command = Publication(clock, canonical, new TransferOrderSubscriptionOwnershipCommand
                {
                    CommandId = id, EntityId = proof.ExecutionId, Proof = stableProof,
                    Subject = new(ActorType.Command, TransferOrderSubscriptionOwnershipCommand.Actor,
                        TransferOrderSubscriptionOwnershipCommand.Verb, proof.ExecutionId.Format())
                }, "ES.Subscription.PositionToOrderTransfer.v1", id.ToString("N"));
                await supervisor.GetProducer(command.Subject.ActorId).SendAsync(command.Subject, command, command.EntityId, context.CancellationToken).ConfigureAwait(false);
            }
        }
        var workflowSource = BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow + ":" + authorization.WorkflowId;
        if (await verifier.IsTerminalAsync(workflowSource, context.CancellationToken).ConfigureAwait(false) ||
            await verifier.ReadWorkflowMarkerAsync(authorization.EntityId, authorization.WorkflowId, context.CancellationToken).ConfigureAwait(false) is not null) return;
        var orderCreation = await verifier.ReadOrderCreationAsync(proof.ExecutionId, context.CancellationToken).ConfigureAwait(false);
        var workflowProof = await verifier.CreateProofAsync(orderCreation.ToDomainEvent(), orderCreation.EventVersion, context.CancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Canonical order creation has no ES/Daily authorization.");
        await verifier.VerifyAsync(workflowProof, true, context.CancellationToken).ConfigureAwait(false);
        var workflowCommandId = CanonicalSubscriptionOwnershipVerifier.WorkflowCommandId(authorization.WorkflowId);
        var transfer = Publication(clock, canonical, new TransferWorkflowSubscriptionOwnershipCommand
        {
            CommandId = workflowCommandId, EntityId = authorization.EntityId, OriginalWorkflowId = authorization.WorkflowId, Proof = workflowProof,
            Subject = new(ActorType.Command, TransferWorkflowSubscriptionOwnershipCommand.Actor,
                TransferWorkflowSubscriptionOwnershipCommand.Verb, authorization.EntityId.Format())
        }, "ES.Subscription.CanonicalToWorkflowTransfer.v1", workflowCommandId.ToString("N"));
        await supervisor.GetProducer(transfer.Subject.ActorId).SendAsync(transfer.Subject, transfer, transfer.EntityId, context.CancellationToken).ConfigureAwait(false);
    }


    internal static T Publication<T>(TimeProvider clock, IEvent canonical, T command, string derivation, string childKey) where T : class
    {
        var original = MessageOrigins.Get(canonical);
        if (original is { ReplayFrameId: not null } && clock is TomasAI.IFM.Shared.Time.IMessageClockIdentity identity &&
            (original.RunId != identity.RunId || original.Generation != identity.Generation))
            throw new InvalidDataException("Canonical ownership recovery cannot rebind a foreign replay generation.");
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity current && original?.ReplayFrameId != current.ReplayFrameId)
        {
            MessageOrigins.ForPublication(command, clock, causationId: original?.ReplayMessageId);
            return command;
        }
        return MessageOrigins.DerivePublication(canonical, command, derivation, childKey);
    }

    /// <summary>Bounded retries from original pending workflow receipts and durable working-order authority.
    /// The existing joined opening-recovery scheduler owns this operation; no new timer or detached work.</summary>
    public async Task RecoverPendingAsync(CancellationToken token)
    {
        foreach (var row in await journal.ReadPendingHandoffsAsync(token).ConfigureAwait(false))
        {
            if (row.ToDomainEvent() is not WorkflowStrategyStateUpdatedEvent workflow || workflow.State.DailyFuturesEntry?.EsDaily is null) continue;
            foreach (var accepted in await handoffs.ReadWorkflowAsync(workflow.WorkflowId.Value, token).ConfigureAwait(false))
            {
                // Creation is immutable and identical to the first enqueued body, even after close or restart.
                var source = await verifier.ReadOrderCreationAsync(accepted.Id, token).ConfigureAwait(false);
                await ProjectRecoveryAsync(source, token).ConfigureAwait(false);
            }
        }
        var current = await store.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false);
        foreach (var owner in current.Authorities.Where(value => value.Owner.WorkflowType == "TradeOrder" && value.Status != DurableAuthorityStatus.Terminal).Take(32))
        {
            var fields = owner.Owner.WorkflowId.Split('.');
            if (fields.Length != 4 || !int.TryParse(fields[0], out var portfolio) || !int.TryParse(fields[1], out var fund) ||
                !int.TryParse(fields[2], out var order) || !Guid.TryParseExact(fields[3], "N", out var attempt)) continue;
            var id = new OrderExecutionId(new(portfolio, fund, order), attempt);
            var accepted = await handoffs.ReadAsync(id, token).ConfigureAwait(false);
            if (accepted?.Order.Components is not { Length: 1 } components || components[0].StrategyKind != TradeStrategyKind.FuturesOutright) continue;
            var positionId = StrategyPositionId.Create(new(portfolio, fund, order, components[0].ReservedTradeId), TradeStrategyKind.FuturesOutright);
            if (await databases.TradeDb.GetStrategyPositionAsync(positionId, token).ConfigureAwait(false) is null) continue;
            await ProjectRecoveryAsync(await verifier.ReadPositionCreationAsync(positionId, token).ConfigureAwait(false), token).ConfigureAwait(false);
        }
        if ((await store.ReadPendingOutboxAsync("IFM", "GLBX.MDP3", 1, token).ConfigureAwait(false)).Count > 0)
            await discovery.ReconcileCurrentAsync(token).ConfigureAwait(false);
    }

    Task ProjectRecoveryAsync(EventLogReadModel source, CancellationToken token) => ProjectAsync(source.ToDomainEvent(),
        new(nameof(CanonicalSubscriptionOwnershipBridge), source.EventVersion, source.EventStreamId,
            new(nameof(CanonicalSubscriptionOwnershipBridge), source.EventVersion, EventProjectorEffectKind.TargetProjection),
            source.CommandId, EventProjectionIdempotencyStrategy.NaturalKeyMutation, token, source.StreamVersion));
}
