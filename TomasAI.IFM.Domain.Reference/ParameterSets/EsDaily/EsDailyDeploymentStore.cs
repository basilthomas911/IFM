using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

public sealed class EsDailyDeploymentStore(IEventSourceActorDbContext source, IDbContextFactory databases)
{
    /// <summary>Finds only the committed deployment owning the selected exact root; historical candidates are never repaired.</summary>
    public async Task<EsDailyDeploymentDefinition?> FindByPortfolioAsync(ParameterVersionRef portfolio, CancellationToken token)
    {
        var ids = await databases.ConfigurationDb.DbReader.GetEsDailyDeploymentOwnersAsync(portfolio, token).ConfigureAwait(false);
        var owners = new List<EsDailyDeploymentDefinition>();
        foreach (var id in ids)
        {
            var current = await ReadAsync(new(id), token).ConfigureAwait(false);
            if (current?.Receipt.Portfolio != portfolio)
                throw new InvalidOperationException("ES_DAILY.OWNERSHIP_PROJECTION_STALE");
            owners.Add(current);
        }
        if (owners.Count > 1) throw new InvalidOperationException("ES_DAILY.ASSIGNED_DEPLOYMENT_AMBIGUOUS");
        return owners.SingleOrDefault();
    }

    /// <summary>Projects committed ownership only; never publishes profiles, activates sessions or dispatches commands.</summary>
    public Task ProjectOwnershipAsync(EsDailyDeploymentDefinition definition, CancellationToken token)
    {
        if (definition.Id.Value == Guid.Empty || definition.Revision <= 0)
            throw new ArgumentException("A committed deployment identity and positive revision are required.", nameof(definition));
        if (!EsDailyDeploymentState.IsComplete(new() { EntityId = definition.Id, Definition = definition }))
            throw new InvalidDataException("ES_DAILY.OWNERSHIP_SNAPSHOT_INVALID");
        return databases.ConfigurationDb.DbWriter.ProjectEsDailyDeploymentOwnerAsync(definition.Id.Value,
            definition.Revision, definition.Receipt.Portfolio, token);
    }

    /// <summary>Rebuilds only this actor's ownership index from its registered streams and existing complete snapshots.</summary>
    public async Task RebuildOwnershipAsync(CancellationToken token)
    {
        var prefix = $"Command.{BeginEsDailyDeploymentCommand.Actor}.";
        var after = string.Empty;
        for (var page = 0; page < 128; page++)
        {
            var streams = await source.ReadActorStreamNamesAsync(BeginEsDailyDeploymentCommand.Actor, after, 256, token).ConfigureAwait(false);
            foreach (var stream in streams)
            {
                if (!stream.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(stream[prefix.Length..], "N", out var id))
                    throw new InvalidDataException("ES_DAILY.OWNERSHIP_STREAM_INVALID");
                var definition = await ReadAsync(new(id), token).ConfigureAwait(false)
                    ?? throw new InvalidDataException("ES_DAILY.OWNERSHIP_SNAPSHOT_MISSING");
                await ProjectOwnershipAsync(definition, token).ConfigureAwait(false);
            }
            if (streams.Length < 256) return;
            if (string.CompareOrdinal(streams[^1], after) <= 0) throw new InvalidDataException("ES_DAILY.OWNERSHIP_CURSOR_INVALID");
            after = streams[^1];
        }
        throw new InvalidOperationException("ES_DAILY.OWNERSHIP_REBUILD_LIMIT_EXCEEDED");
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
