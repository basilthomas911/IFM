using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor;

public sealed class EsDailyStandingGrantCommandContext(IActorSupervisor supervisor)
    : CommandActorContext(supervisor, new ActorMailboxId(ActorType.Command, EsDailyStandingGrantCommandActor.ActorName)),
      ICommandActorContext<EsDailyStandingGrantCommandActor>;
