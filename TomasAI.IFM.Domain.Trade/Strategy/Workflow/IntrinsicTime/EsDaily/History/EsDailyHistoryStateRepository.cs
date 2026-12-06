using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.EventSourcing.Repository;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

public sealed class EsDailyHistoryStateRepository(IEventSourceActorStateFactory factory, IEventSourceActorDbContext source,
    IActorService actors, IEventProjector<EsDailyStrategyHistoryCommandActor> projector, ILogger<EsDailyHistoryStateRepository> logger)
    : BaseEventSourceActorRepository(factory, source, actors, logger), IEventSourceActorStateRepository<EsDailyHistoryCommandState>
{
    public ValueTask<EsDailyHistoryCommandState> LoadStateAsync(ICommand command) => LoadStateAsync(command, default);
    public ValueTask<EsDailyHistoryCommandState> LoadStateAsync(ICommand command, CancellationToken token) => new(
        LoadStateFromLatestCheckpointAsync<EsDailyHistoryCommandState, EsDailyHistoryStateSnapshottedEvent>(command, EsDailyHistoryCommandState.IsComplete, token));
    public ValueTask SaveStateAsync(ICommandActorContext context, EsDailyHistoryCommandState state, ICommand command)
        => SaveStateAsync(context, state, command, default);
    public ValueTask SaveStateAsync(ICommandActorContext context, EsDailyHistoryCommandState state, ICommand command, CancellationToken token)
        => new(SaveStateAndDenormalizeEventsAsync(context, state, command, token));
    protected override ValueTask DenormalizeEventsAsync(ICommandActorContext context, DomainEventCollection events)
        => projector.DomainEventsProjectionAsync(events);
}
