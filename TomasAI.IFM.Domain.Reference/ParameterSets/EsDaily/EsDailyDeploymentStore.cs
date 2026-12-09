using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

public sealed class EsDailyDeploymentStore(IEventSourceActorDbContext source)
{
    /// <summary>Finds only the committed deployment owning the selected exact root; historical candidates are never repaired.</summary>
    public async Task<EsDailyDeploymentDefinition?> FindByPortfolioAsync(ParameterVersionRef portfolio, CancellationToken token)
    {
        var ids = new HashSet<EsDailyDeploymentId>();
        long after = 0;
        const int maximumPages = 128;
        var pages = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (++pages > maximumPages) throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_DISCOVERY_LIMIT_EXCEEDED");
            var rows = await source.ReadEventTypePageAsync(nameof(EsDailyDeploymentStateSnapshottedEvent), after, 256, token).ConfigureAwait(false);
            foreach (var row in rows)
                if (row.ToDomainEvent() is EsDailyDeploymentStateSnapshottedEvent fact && fact.Definition.Receipt.Portfolio == portfolio)
                    ids.Add(fact.EntityId);
            if (rows.Count < 256) break;
            after = rows[^1].EventVersion;
        }
        var owners = new List<EsDailyDeploymentDefinition>();
        foreach (var id in ids)
            if (await ReadAsync(id, token).ConfigureAwait(false) is { } current && current.Receipt.Portfolio == portfolio)
                owners.Add(current);
        if (owners.Count > 1) throw new InvalidOperationException("ES_DAILY.ASSIGNED_DEPLOYMENT_AMBIGUOUS");
        return owners.SingleOrDefault();
    }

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
