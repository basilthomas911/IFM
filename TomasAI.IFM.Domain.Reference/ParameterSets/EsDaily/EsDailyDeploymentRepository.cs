using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.EventSourcing.Repository;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

public sealed class EsDailyDeploymentRepository(IEventSourceActorStateFactory factory, IEventSourceActorDbContext source,
    IActorService actors, IEventProjector<EsDailyDeploymentCommandActor> projector, ILogger<EsDailyDeploymentRepository> logger)
    : BaseEventSourceActorRepository(factory, source, actors, logger), IEventSourceActorStateRepository<EsDailyDeploymentState>
{
    public ValueTask<EsDailyDeploymentState> LoadStateAsync(ICommand command) => LoadStateAsync(command, default);
    public ValueTask<EsDailyDeploymentState> LoadStateAsync(ICommand command, CancellationToken token) => new(
        LoadStateFromLatestCheckpointAsync<EsDailyDeploymentState, EsDailyDeploymentStateSnapshottedEvent>(command, EsDailyDeploymentState.IsComplete, token));
    public ValueTask SaveStateAsync(ICommandActorContext context, EsDailyDeploymentState state, ICommand command) => SaveStateAsync(context, state, command, default);
    public ValueTask SaveStateAsync(ICommandActorContext context, EsDailyDeploymentState state, ICommand command, CancellationToken token)
        => new(SaveStateAndDenormalizeEventsAsync(context, state, command, token));
    protected override ValueTask DenormalizeEventsAsync(ICommandActorContext context, DomainEventCollection events) => projector.DomainEventsProjectionAsync(events);
}
