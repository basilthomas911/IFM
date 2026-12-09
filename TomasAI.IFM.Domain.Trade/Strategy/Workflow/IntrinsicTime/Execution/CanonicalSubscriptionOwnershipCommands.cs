using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Order.Execution.Command.Actor;
using TomasAI.IFM.Domain.Trade.Order.Execution.Command.State;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

/// <summary>Appends genuine ownership facts without rewriting a later workflow or execution financial state.</summary>
public static class CanonicalSubscriptionOwnershipCommands
{
    public static async ValueTask<ServiceResult<GuidResult>> ExecuteAsync(this TransferWorkflowSubscriptionOwnershipCommand command,
        ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, IntrinsicTimeStrategyWorkflowCommandState state)
    {
        var original = await context.Container.Resolve<CanonicalSubscriptionOwnershipVerifier>().VerifyAsync(command.Proof, true).ConfigureAwait(false);
        if (command.OriginalWorkflowId != original.WorkflowId || command.EntityId != original.EntityId)
            return new ServiceFailed<GuidResult>(command.ErrorCode, "Subscription transfer does not belong to the original workflow.");
        var changed = new WorkflowSubscriptionOwnershipTransferredEvent { Id = command.CommandId, CommandId = command.CommandId,
            EntityId = command.EntityId, WorkflowId = command.OriginalWorkflowId, Proof = command.Proof,
            Subject = new(ActorType.Event, "IntrinsicTimeStrategyWorkflow", "SubscriptionOwnershipTransferred", command.EntityId.Format()),
            EventSource = command.EventSource, ReceivedOn = context.Container.Resolve<TimeProvider>().GetUtcNow().UtcDateTime };
        MessageOrigins.DerivePublication(command, changed, "ES.Subscription.WorkflowTransferCommitted.v1", command.CommandId.ToString("N"));
        return state.Update(changed, command) ? new ServiceOk<GuidResult>(new(command.CommandId)) :
            new ServiceFailed<GuidResult>(command.ErrorCode, "Subscription transfer state owner differs.");
    }

    public static async ValueTask<ServiceResult<GuidResult>> ExecuteAsync(this TransferOrderSubscriptionOwnershipCommand command,
        ICommandActorContext<OrderExecutionCommandActor> context, OrderExecutionCommandState state)
    {
        if (command.EntityId != command.Proof.ExecutionId || command.Proof.PositionId == Guid.Empty || state.OrderExecutionDefinition?.Id != command.EntityId)
            return new ServiceFailed<GuidResult>(command.ErrorCode, "Order subscription transfer requires its exact canonical position.");
        await context.Container.Resolve<CanonicalSubscriptionOwnershipVerifier>().VerifyAsync(command.Proof, true).ConfigureAwait(false);
        var changed = new OrderSubscriptionOwnershipTransferredEvent { Id = command.CommandId, CommandId = command.CommandId,
            EntityId = command.EntityId, Proof = command.Proof,
            Subject = new(ActorType.Event, "OrderExecutionEvent", "SubscriptionOwnershipTransferred", command.EntityId.Format()),
            EventSource = command.EventSource, ReceivedOn = context.Container.Resolve<TimeProvider>().GetUtcNow().UtcDateTime };
        MessageOrigins.DerivePublication(command, changed, "ES.Subscription.OrderTransferCommitted.v1", command.CommandId.ToString("N"));
        return state.Update(changed, command) ? new ServiceOk<GuidResult>(new(command.CommandId)) :
            new ServiceFailed<GuidResult>(command.ErrorCode, "Order subscription transfer state owner differs.");
    }
}
