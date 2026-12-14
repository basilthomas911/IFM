using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

public sealed class EsDailyTradeExecutionCommandContext(IActorSupervisor supervisor)
    : CommandActorContext(supervisor, new(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName)),
      ICommandActorContext<EsDailyTradeExecutionCommandActor>;
