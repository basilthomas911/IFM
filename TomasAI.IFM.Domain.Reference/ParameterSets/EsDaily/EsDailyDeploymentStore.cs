using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

public sealed class EsDailyDeploymentStore(IEventSourceActorDbContext source)
{
    public async Task<EsDailyDeploymentDefinition?> ReadAsync(EsDailyDeploymentId id, CancellationToken token)
    {
        var subject = new ActorSubject(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, id.Format());
        var stream = await source.GetEventStreamIdFromDbAsync(subject.StreamId).ConfigureAwait(false);
        if (stream is null) return null;
        var state = new EsDailyDeploymentState();
        await source.MapReduceActorEventStreamFromCreationWithCheckpointAsync<EsDailyDeploymentState, EsDailyDeploymentStateSnapshottedEvent>(
            stream.EventStreamId, state.ReplayEvents, token).ConfigureAwait(false);
        return state.Definition;
    }
}
