using MessagePack;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

/// <summary>Off-path keyed source persistence. No reference to this repository belongs in submission processing.</summary>
public sealed class EsDailyExecutionEventStore(IEventSourceActorDbReadContext reads, IPostgresEventTransaction transactions)
{
    /// <summary>Reads original sources through one committed head, including facts preceding checkpoints.</summary>
    public Task<EsDailyTradeExecutionChangedEvent[]> ReadSourcesAsync(string lane,int maximum,CancellationToken token = default)
        => ReadOriginalSourcesAsync(reads,lane,maximum,token);

    public static async Task<EsDailyTradeExecutionChangedEvent[]> ReadOriginalSourcesAsync(IEventSourceActorDbReadContext reads,
        string lane,int maximum,CancellationToken token = default)
    {
        if (maximum is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(maximum));
        var stream=ValidateLane(lane);
        var identity=await reads.GetEventStreamIdFromDbAsync(stream).ConfigureAwait(false);
        if (identity is null) return [];
        var sources=new List<EsDailyTradeExecutionChangedEvent>();
        await reads.MapReduceActorEventStreamFromCreationAsync<EsDailyTradeExecutionCommandState>(identity.EventStreamId,rows =>
        {
            foreach(var row in rows)
            {
                if (sources.Count == maximum || row.ToDomainEvent() is not EsDailyTradeExecutionChangedEvent fact ||
                    row.EventVersion <= 0 || row.StreamVersion != sources.Count+1 || fact.Revision != row.StreamVersion || fact.AggregateId != stream)
                    throw new InvalidDataException("ES_DAILY.SOURCE_HISTORY_INCOMPLETE_OR_UNBOUNDED");
                sources.Add(fact with { EventId=row.EventVersion });
            }
        },token).ConfigureAwait(false);
        return sources.ToArray();
    }

    public async Task<EsDailyTradeExecutionCommandState> LoadAsync(string lane, CancellationToken token = default)
    {
        var stream = ValidateLane(lane);
        var window = await reads.ReadAggregateCheckpointWindowAsync(stream, stream + ".Snapshot", token).ConfigureAwait(false);
        var checkpointRows = window.Rows.Where(x => x.Kind == AggregateCheckpointRowKind.IndexedCheckpoint).ToArray();
        if (checkpointRows.Length > 1) throw new InvalidDataException("Multiple owner checkpoints in a keyed recovery window.");
        EsDailyTradeExecutionCheckpointEvent? checkpoint = null;
        if (checkpointRows.SingleOrDefault() is { } row)
        {
            checkpoint = row.Event?.ToDomainEvent() as EsDailyTradeExecutionCheckpointEvent
                ?? throw new InvalidDataException("Unexpected ES/Daily checkpoint type.");
            if (checkpoint.SourceRevision != row.SourceRevision)
                throw new InvalidDataException("Checkpoint index disagrees with its source revision.");
        }
        var tail = window.Rows.Where(x => x.Kind == AggregateCheckpointRowKind.SourceEvent).Select(x =>
        {
            var source = x.Event?.ToDomainEvent() as EsDailyTradeExecutionChangedEvent
                ?? throw new InvalidDataException("Unexpected ES/Daily source type.");
            if (source.Revision != x.Event!.StreamVersion)
                throw new InvalidDataException("Source payload disagrees with its indexed revision.");
            return source;
        }).ToArray();
        var state = new EsDailyTradeExecutionCommandState();
        state.RestoreCommitted(stream, checkpoint, tail, window.Head);
        return state;
    }

    /// <summary>Idempotent after a lost commit reply. Callback is after commit and must deduplicate immutable event IDs.</summary>
    public async Task CommitAsync(string lane, IReadOnlyList<EsDailyTradeExecutionChangedEvent> events,
        Func<IReadOnlyList<EsDailyTradeExecutionChangedEvent>, CancellationToken, Task> publishCommitted,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(publishCommitted);
        var stream = ValidateLane(lane);
        if (events.Count is < 1 or > 3 || events.Any(x => x.AggregateId != stream || x.Id == Guid.Empty || x.CommandId == Guid.Empty) ||
            events.Select((x, i) => x.Revision == events[0].Revision + i).Any(valid => !valid))
            throw new InvalidDataException("Execution source batch must be bounded, contiguous and owned by one exact stream.");
        var committed = new List<EsDailyTradeExecutionChangedEvent>();
        foreach (var source in events)
        {
            var rows = await reads.FindAggregateEventsAsync(stream, source.CommandId, token).ConfigureAwait(false);
            if (rows.Count == 0) break;
            if (rows.Count != 1 || rows[0].ToDomainEvent() is not EsDailyTradeExecutionChangedEvent existing ||
                !SameBusinessEvent(existing, source) || rows[0].StreamVersion != source.Revision)
                throw new InvalidDataException("Execution command identity conflicts with its committed history.");
            committed.Add(existing with { EventId = rows[0].EventVersion });
        }
        if (committed.Count != 0 && committed.Count != events.Count)
            throw new InvalidDataException("An atomic execution source batch is only partially present.");
        if (committed.Count == 0)
        {
            var state = await LoadAsync(lane, token).ConfigureAwait(false);
            if (state.Revision != events[0].Revision - 1)
                throw new InvalidDataException("Execution source writer is not at the expected committed revision.");
            // Reconstruct a writer-owned copy. Never read or checkpoint mutable live actor state.
            var next = new EsDailyTradeExecutionCommandState();
            next.RestoreCommitted(stream, state.Revision == 0 ? null : state.CaptureCheckpoint(stream, events[0].ReceivedOn),
                events, events[^1].Revision);
            await transactions.ExecuteOnceAsync(async (db, cancellation) =>
            {
                foreach (var source in events)
                    await db.AppendAsync(new(stream, source.CommandId, source, source.Revision - 1), cancellation).ConfigureAwait(false);
                if (next.Revision / 32 != state.Revision / 32)
                    await db.AppendAggregateCheckpointAsync(stream, stream + ".Snapshot", next.Revision,
                        next.CaptureCheckpoint(stream, events[^1].ReceivedOn), cancellation).ConfigureAwait(false);
                return true;
            }, token).ConfigureAwait(false);
            committed.AddRange(events);
        }
        // A publication failure retries only committed facts. This callback can never submit broker orders.
        await publishCommitted(committed, token).ConfigureAwait(false);
    }

    static bool SameBusinessEvent(EsDailyTradeExecutionChangedEvent left, EsDailyTradeExecutionChangedEvent right)
        => MessagePackSerializer.Serialize(left with { EventId = 0 }).AsSpan()
            .SequenceEqual(MessagePackSerializer.Serialize(right with { EventId = 0 }));

    static string ValidateLane(string lane)
    {
        if (string.IsNullOrWhiteSpace(lane) || lane.Length > 512 || !lane.StartsWith("Emulator/", StringComparison.Ordinal) ||
            !lane.EndsWith("/ES/Daily", StringComparison.Ordinal))
            throw new ArgumentException("An exact emulator ES/Daily owner lane is required.", nameof(lane));
        return EsDailyTradeExecutionCommandState.SourceStream(lane);
    }
}

