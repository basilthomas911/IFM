using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyHistorySourceSnapshot(EsDailyHistoryDefinition Definition, long EventLogId, long StreamVersion);

/// <summary>Read-only checkpoint views at one committed source head; no file/cache authority or business dispatch.</summary>
public sealed class EsDailySourceReadStore(IEventSourceActorDbContext source)
{
    public async Task<EsDailyGuardSnapshot?> GuardSnapshotAsync(EsDailyHistoryEntityId id, Guid calculationId, CancellationToken token = default)
    {
        var subject = new ActorSubject(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, id.Format());
        var history = await HistoryAsync(id, token).ConfigureAwait(false);
        if (history?.Calibrations.SingleOrDefault(value => value.Id == calculationId)?.Guard is { CalculationCommandId: var command }
            && command != Guid.Empty)
        {
            var rows = await source.FindAggregateEventsAsync(subject.StreamId, command, token).ConfigureAwait(false);
            var receipt = rows.SingleOrDefault(row => row.ToDomainEvent() is EsDailyGuardCalibratedEvent fact
                && fact.Id == calculationId && fact.EntityId == id);
            return receipt?.ToDomainEvent() is EsDailyGuardCalibratedEvent found
                ? found.Calibration.Guard with { CalculationEventLogId = receipt.EventVersion } : null;
        }
        var stream = await source.GetEventStreamIdFromDbAsync(subject.StreamId).ConfigureAwait(false);
        if (stream is null) return null;
        EsDailyGuardSnapshot? result = null;
        await source.MapReduceActorEventStreamFromCreationAsync<EsDailyHistoryCommandState>(stream.EventStreamId, rows =>
        {
            foreach (var row in rows)
                if (row.ToDomainEvent() is EsDailyGuardCalibratedEvent fact && fact.Id == calculationId && fact.EntityId == id)
                    result = fact.Calibration.Guard with { CalculationEventLogId = row.EventVersion };
        }, token).ConfigureAwait(false);
        return result;
    }

    public async Task<EsDailyHistoryDefinition?> HistoryAsync(EsDailyHistoryEntityId id, CancellationToken token = default)
        => (await HistorySnapshotAsync(id, token).ConfigureAwait(false))?.Definition;

    public async Task<EsDailyHistorySourceSnapshot?> HistorySnapshotAsync(EsDailyHistoryEntityId id, CancellationToken token = default)
    {
        var subject = new ActorSubject(ActorType.Command, AcceptEsDailyHistorySessionCommand.Actor, AcceptEsDailyHistorySessionCommand.Verb, id.Format());
        var stream = await source.GetEventStreamIdFromDbAsync(subject.StreamId).ConfigureAwait(false);
        if (stream is null) return null;
        var state = new EsDailyHistoryCommandState();
        long eventLogId = 0, streamVersion = 0;
        await source.MapReduceActorEventStreamFromCreationWithCheckpointAsync<EsDailyHistoryCommandState, EsDailyHistoryStateSnapshottedEvent>(
            stream.EventStreamId, rows =>
            {
                var captured = rows.ToArray();
                foreach (var row in captured)
                    if (row.ToDomainEvent() is EsDailyHistoryStateSnapshottedEvent)
                    { eventLogId = row.EventVersion; streamVersion = row.StreamVersion; }
                state.ReplayEvents(captured);
            }, token).ConfigureAwait(false);
        return state.Definition is { } definition ? new(definition, eventLogId, streamVersion) : null;
    }
    public async Task<EsDailySessionDefinition?> SessionAsync(EsDailySessionEntityId id, CancellationToken token = default)
    {
        var stream = await source.GetEventStreamIdFromDbAsync(id.CommandStream).ConfigureAwait(false);
        if (stream is null) return null;
        var state = new EsDailySessionCommandState();
        await source.MapReduceActorEventStreamFromCreationWithCheckpointAsync<EsDailySessionCommandState, EsDailySessionStateSnapshottedEvent>(
            stream.EventStreamId, state.ReplayEvents, token).ConfigureAwait(false);
        return state.Definition;
    }

    public async Task<EsDailyExitSourceFrame[]> ExitFramesAsync(EsDailySessionEntityId id, Guid epoch, CancellationToken token = default)
    {
        var stream = await source.GetEventStreamIdFromDbAsync(id.CommandStream).ConfigureAwait(false);
        if (stream is null) return [];
        var rows = new List<TomasAI.IFM.Shared.EventSourcing.ViewModels.EventStreamReadModel>();
        // FindAggregateEventsAsync(stream, null) reads only the creation fact. Exit
        // catch-up requires every journal batch through one committed stream head.
        await source.MapReduceActorEventStreamFromCreationAsync<EsDailySessionCommandState>(stream.EventStreamId,
            batch => rows.AddRange(batch), token).ConfigureAwait(false);
        var frames = new List<EsDailyExitSourceFrame>();
        long lastOrdinal = 0, lastNs = 0;
        foreach (var row in rows.OrderBy(value => value.StreamVersion))
        {
            if (row.ToDomainEvent() is not EsDailyFramesObservedEvent batch) continue;
            if (batch.EntityId != id || batch.SourceEpoch != epoch || batch.PreviousOrdinal != lastOrdinal
                || batch.PreviousNs != lastNs || batch.Frames.Length == 0)
                throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_GAP");
            foreach (var frame in batch.Frames)
            {
                if (frame.Ordinal != lastOrdinal + 1 || frame.EventNs < lastNs)
                    throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_GAP");
                frames.Add(frame); lastOrdinal = frame.Ordinal; lastNs = frame.EventNs;
            }
        }
        return frames.ToArray();
    }
}
