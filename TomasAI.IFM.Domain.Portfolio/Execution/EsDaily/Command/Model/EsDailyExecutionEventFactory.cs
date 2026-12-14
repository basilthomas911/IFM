using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

public static class EsDailyExecutionEventFactory
{
    public static EsDailyTradeExecutionChangedEvent Create(EsDailyTradeExecutionCommandState state, ICommand command,
        Guid generation, EsDailyExecutionChange change, DateTime now)
    {
        if (!change.Accepted) throw new InvalidOperationException("Rejected computations cannot create source events.");
        if (change.Transition == EsDailyExecutionTransition.Reserved && change.Hold is not { OrderId: > 0, TradeId: > 0 })
            throw new InvalidOperationException("Unallocated admission metadata cannot become a reservation source event.");
        var source = new EsDailyTradeExecutionChangedEvent
        {
            Subject = command.Subject with { ActorType = ActorType.Event, Verb = nameof(EsDailyTradeExecutionChangedEvent) },
            Id = Guid.NewGuid(), CommandId = command.CommandId,
            AggregateId = command.StreamId, ReceivedOn = now, Revision = checked(state.Revision + 1),
            OwnerGeneration = generation, Transition = change.Transition, Grant = change.Grant,
            BrokerOwnerEpoch = change.BrokerOwnerEpoch, Hold = change.Hold, IntentId = change.IntentId,
            Exposure = change.Exposure, Category = change.Reason, BrokerOrderId = change.BrokerOrderId,
            Proposal = change.Proposal, Recovery = change.Recovery, Retirement = change.Retirement
        };
        return MessageOrigins.DerivePublication(command, source, "es-daily-execution-source/v1", change.Transition.ToString());
    }
}
