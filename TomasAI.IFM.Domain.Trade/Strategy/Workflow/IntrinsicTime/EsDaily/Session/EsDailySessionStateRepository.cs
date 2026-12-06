using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.EventSourcing.Repository;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

public sealed class EsDailySessionStateRepository(IEventSourceActorStateFactory factory, IEventSourceActorDbContext source,
    IActorService actors, IEventProjector<EsDailyStrategySessionCommandActor> projector, ILogger<EsDailySessionStateRepository> logger)
    : BaseEventSourceActorRepository(factory, source, actors, logger), IEventSourceActorStateRepository<EsDailySessionCommandState>
{
    public ValueTask<EsDailySessionCommandState> LoadStateAsync(ICommand command) => LoadStateAsync(command, default);
    public ValueTask<EsDailySessionCommandState> LoadStateAsync(ICommand command, CancellationToken token) => new(
        LoadStateFromLatestCheckpointAsync<EsDailySessionCommandState, EsDailySessionStateSnapshottedEvent>(command, EsDailySessionCommandState.IsComplete, token));
    public ValueTask SaveStateAsync(ICommandActorContext context, EsDailySessionCommandState state, ICommand command)
        => SaveStateAsync(context, state, command, default);
    public ValueTask SaveStateAsync(ICommandActorContext context, EsDailySessionCommandState state, ICommand command, CancellationToken token)
        => new(SaveStateAndDenormalizeEventsAsync(context, state, command, token));
    protected override ValueTask DenormalizeEventsAsync(ICommandActorContext context, DomainEventCollection events)
        => projector.DomainEventsProjectionAsync(events);
}
