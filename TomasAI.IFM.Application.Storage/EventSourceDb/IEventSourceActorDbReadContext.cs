using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Storage.EventSourceDb;

/// <summary>
/// Defines asynchronous actor event-source database queries.
/// </summary>
public interface IEventSourceActorDbReadContext
{
    /// <summary>Reads one bounded lexical page of committed command streams with single-token entity identities, excluding snapshot sidecars and without reading event payloads.</summary>
    /// <param name="actorName">The caller-validated canonical actor name.</param>
    /// <param name="afterStream">Exclusive lexical stream cursor.</param>
    /// <param name="limit">Caller-validated bounded page size.</param>
    /// <param name="token">Cancels the query.</param>
    /// <returns>Committed stream names in lexical order.</returns>
    Task<string[]> ReadActorStreamNamesAsync(string actorName, string afterStream, int limit, CancellationToken token = default);

    /// <summary>Reads at most two exact original event identities and their actual owning streams in one command.</summary>
    /// <param name="firstEventId">The first original event-log identity, validated positive by the owning caller.</param>
    /// <param name="secondEventId">The second caller-validated positive identity; it may equal the first.</param>
    /// <param name="token">Cancels the actual joined database operation.</param>
    /// <returns>Exact original rows and nullable stream ownership, without business interpretation.</returns>
    Task<IReadOnlyList<EventLogOwnershipReadModel>> ReadEventLogOwnershipPairAsync(long firstEventId, long secondEventId, CancellationToken token);

    /// <summary>Pages original sources and exact current projection dispositions at a pinned source fence.</summary>
    /// <param name="afterEventId">Exclusive global source cursor.</param>
    /// <param name="throughEventId">Inclusive pinned source fence, or maximum for the first page.</param>
    /// <param name="limit">Maximum original sources in the page.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>Original sources and their current owner dispositions.</returns>
    Task<IReadOnlyList<RequiredProjectionAuditRow>> ReadRequiredProjectionAuditPageAsync(long afterEventId, long throughEventId, int limit, CancellationToken token)
        => throw new NotSupportedException("Required projection disposition paging is not implemented.");

    /// <summary>Reads the committed successor of an exactly sealed native source boundary.</summary>
    /// <param name="transaction">The caller-owned read transaction.</param>
    /// <param name="stream">The exact original source stream.</param>
    /// <param name="prior">The predecessor source epoch.</param>
    /// <param name="ordinal">The predecessor's sealed final ordinal.</param>
    /// <param name="sequence">The predecessor's original journal input identifier.</param>
    /// <param name="token">Cancels the database read.</param>
    /// <returns>The committed successor, or null when that exact boundary has no bridge.</returns>
    Task<Guid?> ReadFuturesItiEpochSuccessorAsync(EnlistedEventTransaction transaction, string stream, Guid prior, long ordinal, long sequence, CancellationToken token);
        /// <summary>Performs the ReadPendingFuturesItiInputsAsync persistence operation without actor coordination.</summary>
        /// <param name="token">The caller-supplied token.</param>
        /// <returns>The database operation result.</returns>
        IAsyncEnumerable<FuturesItiStoredInput> ReadPendingFuturesItiInputsAsync(CancellationToken token);
        /// <summary>Performs the ReadFuturesItiCheckpointInputsAsync persistence operation without actor coordination.</summary>
        /// <param name="transaction">The caller-supplied transaction.</param>
        /// <param name="token">The caller-supplied token.</param>
        /// <returns>The database operation result.</returns>
        Task<IReadOnlyList<FuturesItiStoredInput>> ReadFuturesItiCheckpointInputsAsync(EnlistedEventTransaction transaction, CancellationToken token);
        /// <summary>Performs the ReadOriginalFuturesItiSourceAsync persistence operation without actor coordination.</summary>
        /// <param name="transaction">The caller-supplied transaction.</param>
        /// <param name="stream">The caller-supplied stream.</param>
        /// <param name="epoch">The caller-supplied epoch.</param>
        /// <param name="ordinal">The caller-supplied ordinal.</param>
        /// <param name="token">The caller-supplied token.</param>
        /// <returns>The database operation result.</returns>
        Task<IReadOnlyList<FuturesItiStoredInput>> ReadOriginalFuturesItiSourceAsync(EnlistedEventTransaction transaction, string stream, Guid epoch, long ordinal, CancellationToken token);
        /// <summary>Reads one bounded page of immutable originals within an exact, caller-proven sealed epoch.</summary>
        /// <param name="transaction">The owning transaction.</param>
        /// <param name="stream">Exact source stream.</param>
        /// <param name="epoch">Exact source epoch.</param>
        /// <param name="after">Exclusive committed ordinal.</param>
        /// <param name="through">Inclusive sealed ordinal.</param>
        /// <param name="maximum">Caller-validated page limit.</param>
        /// <param name="token">Cancels the query.</param>
        /// <returns>Original journal rows in ordinal order.</returns>
        Task<IReadOnlyList<FuturesItiStoredInput>> ReadOriginalFuturesItiRangeAsync(EnlistedEventTransaction transaction, string stream, Guid epoch,
            long after, long through, int maximum, CancellationToken token) => throw new NotSupportedException();
        /// <summary>Performs the ReadFuturesItiRetiredEpochsAsync persistence operation without actor coordination.</summary>
        /// <param name="transaction">The caller-supplied transaction.</param>
        /// <param name="token">The caller-supplied token.</param>
        /// <returns>The database operation result.</returns>
        Task<IReadOnlyList<FuturesItiRetiredEpoch>> ReadFuturesItiRetiredEpochsAsync(EnlistedEventTransaction transaction, CancellationToken token);


    /// <summary>Reads the committed source head, newest qualified checkpoint and replay tail in one statement.</summary>
    /// <param name="stream">The exact event stream name.</param>
    /// <param name="sidecar">The sidecar supplied by the caller.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <param name="through">The inclusive upper revision bound for the read.</param>
    /// <param name="maximumCheckpointRevision">The maximum checkpoint revision supplied by the caller.</param>
    /// <param name="replayAfter">The replay after supplied by the caller.</param>
    /// <returns>The selected rows in the query's defined order.</returns>
    Task<AggregateCheckpointWindow> ReadAggregateCheckpointWindowAsync(string stream, string sidecar,
        CancellationToken cancellationToken, long through = long.MaxValue, long maximumCheckpointRevision = long.MaxValue, long replayAfter = -1);
    /// <summary>Finds creation evidence or a bounded command outcome without replaying the whole stream.</summary>
    /// <param name="stream">The exact event stream name.</param>
    /// <param name="commandId">The originating command identity.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>The database result for the requested operation.</returns>
    Task<IReadOnlyList<EventStreamReadModel>> FindAggregateEventsAsync(string stream, Guid? commandId, CancellationToken cancellationToken);
    /// <summary>Pages original events of one exact registered event name without source mutation.</summary>
    /// <param name="eventName">The exact registered event name.</param>
    /// <param name="afterEventId">Exclusive event-version cursor.</param>
    /// <param name="limit">The caller-bounded maximum rows.</param>
    /// <param name="token">Cancels the database read.</param>
    /// <returns>Original source rows in increasing event-version order.</returns>
    Task<IReadOnlyList<EventLogReadModel>> ReadEventTypePageAsync(string eventName, long afterEventId, int limit, CancellationToken token)
        => throw new NotSupportedException("Owning event-type source paging is not implemented.");
    /// <summary>Reads a concern and legacy prefix at one committed PostgreSQL statement boundary.</summary>
    /// <param name="concernStream">The concern stream supplied by the caller.</param>
    /// <param name="legacyStream">The legacy stream supplied by the caller.</param>
    /// <param name="checkpointType">The checkpoint type supplied by the caller.</param>
    /// <param name="useCheckpoint">The use checkpoint supplied by the caller.</param>
    /// <param name="reduce">The reduce supplied by the caller.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>Completion of the database operation.</returns>
    Task ReadConcernCheckpointWindowAsync(string concernStream, string legacyStream, Type checkpointType,
        bool useCheckpoint, Action<IEnumerable<ConcernCheckpointRow>> reduce, CancellationToken cancellationToken);

    /// <summary>Restores independently replacing state components from their latest source snapshots at one committed head.</summary>
    /// <remarks>The owning repository must declare every retained state component; delta events are not eligible snapshots.</remarks>
    /// <param name="eventStreamId">The numeric identity of the resolved event stream.</param>
    /// <param name="reducerAction">The reducer action supplied by the caller.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>Completion of the database operation.</returns>
    ValueTask MapReduceActorEventStreamFromLatestSnapshotsAsync<TState, TFirst, TSecond>(
        long eventStreamId, Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken = default)
        where TState : IActorState<TState>
        where TFirst : IEvent
        where TSecond : IEvent;

    /// <summary>Restores creation and the committed head for a reducer with no retained business fields.</summary>
    /// <param name="eventStreamId">The numeric identity of the resolved event stream.</param>
    /// <param name="reducerAction">The reducer action supplied by the caller.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>Completion of the database operation.</returns>
    ValueTask MapReduceStatelessActorEventStreamFromCreationAsync<TState>(
        long eventStreamId, Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken = default)
        where TState : IActorState<TState>, IStatelessCreationSnapshotState;

    /// <summary>Replays the stream creation fact and its tail through one captured committed head.</summary>
    /// <typeparam name="TState">The state reconstructed from the source facts.</typeparam>
    /// <param name="eventStreamId">The persisted stream identity.</param>
    /// <param name="reducerAction">The reducer receiving ordered source facts.</param>
    /// <param name="cancellationToken">Cancels the source read.</param>
    /// <returns>Completion of the database operation.</returns>
    ValueTask MapReduceActorEventStreamFromCreationAsync<TState>(
        long eventStreamId,
        Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken = default)
        where TState : IActorState<TState>;

    /// <summary>Reads creation and the newest complete checkpoint across the declared event types, followed by its tail.</summary>
    /// <param name="eventStreamId">The numeric identity of the resolved event stream.</param>
    /// <param name="checkpointTypes">The checkpoint types supplied by the caller.</param>
    /// <param name="reducerAction">The reducer action supplied by the caller.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>Completion of the database operation.</returns>
    ValueTask MapReduceActorEventStreamFromCreationWithCheckpointsAsync<TState>(
        long eventStreamId, IReadOnlyList<Type> checkpointTypes,
        Action<IEnumerable<EventStreamReadModel>> reducerAction, CancellationToken cancellationToken = default)
        where TState : IActorState<TState>;

    /// <summary>Reads creation plus an explicitly declared complete checkpoint and its remaining tail.</summary>
    /// <param name="eventStreamId">The numeric identity of the resolved event stream.</param>
    /// <param name="reducerAction">The reducer action supplied by the caller.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>Completion of the database operation.</returns>
    ValueTask MapReduceActorEventStreamFromCreationWithCheckpointAsync<TState, TCheckpoint>(
        long eventStreamId, Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken = default)
        where TState : IActorState<TState>
        where TCheckpoint : IEvent;

    /// <summary>Resolves a named stream, fresh checkpoint aliases and its committed replay window together.</summary>
    /// <remarks>Unknown compatible CLR spellings retain the exact registry-resolved compatibility read. No metadata is created by this read.</remarks>
    /// <typeparam name="TState">The owning reducer state.</typeparam>
    /// <typeparam name="TCheckpoint">The complete replacement checkpoint event.</typeparam>
    /// <param name="eventStream">The exact persisted stream name.</param>
    /// <param name="reducerAction">Consumes the creation, newest checkpoint and ordered tail.</param>
    /// <param name="cancellationToken">Cancels the actual database reads.</param>
    /// <returns>Completion of the fresh read and reduction.</returns>
    ValueTask MapReduceActorEventStreamFromCreationWithCheckpointAsync<TState, TCheckpoint>(
        string eventStream, Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken = default)
        where TState : IActorState<TState>
        where TCheckpoint : IEvent;

    /// <summary>Get Event Stream Id From Db using the event-source persistence services.</summary>
    /// <param name="eventStream">The event stream name.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventStreamIdReadModel?> GetEventStreamIdFromDbAsync(string eventStream);
    /// <summary>Reads committed stream metadata without loading or replaying event payloads.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<long> GetCommittedStreamVersionAsync(long eventStreamId, CancellationToken cancellationToken = default);
    /// <summary>Reads the current stream head by name without a separate identity lookup or event payload read.</summary>
    /// <param name="eventStream">The exact event stream name.</param>
    /// <param name="cancellationToken">Cancels the database operation.</param>
    /// <returns>The selected rows in the query's defined order.</returns>
    Task<long> GetCommittedStreamVersionAsync(string eventStream, CancellationToken cancellationToken = default);
    /// <summary>Get Command Log using the event-source persistence services.</summary>
    /// <param name="commandId">The originating command identifier.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<CommandLogReadModel?> GetCommandLogAsync(Guid commandId);
    /// <summary>Has Event For Command using the event-source persistence services.</summary>
    /// <param name="commandId">The originating command identifier.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<bool> HasEventForCommandAsync(Guid commandId);

    /// <summary>Get Event Projector State using the event-source persistence services.</summary>
    /// <param name="eventId">The source event identifier.</param>
    /// <param name="projectorName">The projector identity.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventProjectorStateReadModel?> GetEventProjectorStateAsync(long eventId, string projectorName);
    /// <summary>Get Event Projector State using the event-source persistence services.</summary>
    /// <param name="eventId">The source event identifier.</param>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventProjectorStateReadModel?> GetEventProjectorStateAsync(
        long eventId,
        string projectorName,
        CancellationToken cancellationToken);
    /// <summary>Get Event Log By Event Id using the event-source persistence services.</summary>
    /// <param name="eventId">The source event identifier.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventLogReadModel?> GetEventLogByEventIdAsync(
        long eventId,
        CancellationToken cancellationToken = default);
    /// <summary>Get Event Projector Execution State using the event-source persistence services.</summary>
    /// <param name="identity">The caller-qualified projector and event identity.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventProjectorExecutionStateReadModel?> GetEventProjectorExecutionStateAsync(
        EventProjectorIdentity identity,
        CancellationToken cancellationToken = default);
    /// <summary>Get Event Projector Stream Checkpoint using the event-source persistence services.</summary>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventProjectorStreamCheckpointReadModel?> GetEventProjectorStreamCheckpointAsync(
        string projectorName,
        long eventStreamId,
        CancellationToken cancellationToken = default);
    /// <summary>Has Earlier Unresolved Event Projector Execution using the event-source persistence services.</summary>
    /// <param name="identity">The caller-qualified projector and event identity.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<bool> HasEarlierUnresolvedEventProjectorExecutionAsync(
        EventProjectorIdentity identity,
        CancellationToken cancellationToken = default);
    /// <summary>Get Event Projector Operational State Page using the event-source persistence services.</summary>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="status">The requested projector or outbox status.</param>
    /// <param name="afterEventId">The exclusive event identifier page cursor.</param>
    /// <param name="batchSize">The maximum number of records to return or claim.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<IReadOnlyList<EventProjectorExecutionStateReadModel>> GetEventProjectorOperationalStatePageAsync(
        string projectorName,
        EventProjectorOperationalStatus status,
        long afterEventId,
        int batchSize,
        CancellationToken cancellationToken = default);
    /// <summary>Get Event Projector Operational Snapshot using the event-source persistence services.</summary>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<EventProjectorOperationalSnapshotReadModel> GetEventProjectorOperationalSnapshotAsync(
        string projectorName,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);
    /// <summary>Get Event Projector Recovery Page using the event-source persistence services.</summary>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="eventNames">The event names to include.</param>
    /// <param name="afterEventId">The exclusive event identifier page cursor.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="batchSize">The maximum number of records to return or claim.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<IReadOnlyList<EventProjectorRecoveryItemReadModel>> GetEventProjectorRecoveryPageAsync(
        string projectorName,
        IReadOnlyCollection<string> eventNames,
        long afterEventId,
        DateTime nowUtc,
        int batchSize,
        CancellationToken cancellationToken = default);
    /// <summary>Get Uncompleted Event Projector Events using the event-source persistence services.</summary>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="eventNames">The event names to include.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<ICollection<EventLogReadModel>> GetUncompletedEventProjectorEventsAsync(
        string projectorName,
        IReadOnlyCollection<string> eventNames);
    /// <summary>Get Uncompleted Event Projector Events using the event-source persistence services.</summary>
    /// <param name="projectorName">The projector identity.</param>
    /// <param name="eventNames">The event names to include.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The typed result of the event-source operation.</returns>
    Task<ICollection<EventLogReadModel>> GetUncompletedEventProjectorEventsAsync(
        string projectorName,
        IReadOnlyCollection<string> eventNames,
        CancellationToken cancellationToken);

    /// <summary>Reads the latest source snapshot and the subsequent events in its stream.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <typeparam name="TSnapshot">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The typed result of the event-source operation.</returns>
    ValueTask<ICollection<EventStreamReadModel>> GetEventsFromSnapshotAsync<TSnapshot>(long eventStreamId)
        where TSnapshot : IEvent;

    /// <summary>Map Reduce Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamAsync<TState>(
        long eventStreamId,
        Action<IEnumerable<EventStreamReadModel>> reducerAction)
        where TState : IActorState<TState>;
    /// <summary>Map Reduce Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamAsync<TState>(
        long eventStreamId,
        Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken)
        where TState : IActorState<TState>;
    /// <summary>Map Reduce Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="lastNRange">The number of recent matching events to load.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TEvent">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamAsync<TState, TEvent>(
        long eventStreamId,
        int lastNRange,
        Action<IEnumerable<EventStreamReadModel>> reducerAction)
        where TState : IActorState<TState>
        where TEvent : IEvent;
    /// <summary>Map Reduce Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="lastNRange">The number of recent matching events to load.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TEvent">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamAsync<TState, TEvent>(
        long eventStreamId,
        int lastNRange,
        Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken)
        where TState : IActorState<TState>
        where TEvent : IEvent;
    /// <summary>Map Reduce Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TSnapshot">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamAsync<TState, TSnapshot>(
        long eventStreamId,
        Action<IEnumerable<EventStreamReadModel>> reducerAction)
        where TState : IActorState<TState>
        where TSnapshot : IEvent;
    /// <summary>Map Reduce Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TSnapshot">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamAsync<TState, TSnapshot>(
        long eventStreamId,
        Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken)
        where TState : IActorState<TState>
        where TSnapshot : IEvent;
    /// <summary>Map Reduce Actor Event Stream From Snapshot Last NRange using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="lastNRange">The number of recent matching events to load.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TSnapshot">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TRangeEvent">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamFromSnapshotLastNRangeAsync<TState, TSnapshot, TRangeEvent>(
        long eventStreamId,
        int lastNRange,
        Action<IEnumerable<EventStreamReadModel>> reducerAction)
        where TState : IActorState<TState>
        where TSnapshot : IEvent
        where TRangeEvent : IEvent;
    /// <summary>Map Reduce Actor Event Stream From Snapshot Last NRange using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="lastNRange">The number of recent matching events to load.</param>
    /// <param name="reducerAction">The reducer applied to the loaded stream events.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TSnapshot">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TRangeEvent">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The completion of the persistence operation.</returns>
    ValueTask MapReduceActorEventStreamFromSnapshotLastNRangeAsync<TState, TSnapshot, TRangeEvent>(
        long eventStreamId,
        int lastNRange,
        Action<IEnumerable<EventStreamReadModel>> reducerAction,
        CancellationToken cancellationToken)
        where TState : IActorState<TState>
        where TSnapshot : IEvent
        where TRangeEvent : IEvent;

    /// <summary>Load Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The typed result of the event-source operation.</returns>
    ValueTask<ICollection<EventStreamReadModel>> LoadActorEventStreamAsync<TState>(long eventStreamId)
        where TState : IActorState<TState>;
    /// <summary>Load Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <param name="lastNRange">The number of recent matching events to load.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TEvent">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The typed result of the event-source operation.</returns>
    ValueTask<ICollection<EventStreamReadModel>> LoadActorEventStreamAsync<TState, TEvent>(
        long eventStreamId,
        int lastNRange)
        where TState : IActorState<TState>
        where TEvent : IEvent;
    /// <summary>Load Actor Event Stream using the event-source persistence services.</summary>
    /// <param name="eventStreamId">The event stream identifier.</param>
    /// <typeparam name="TState">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <typeparam name="TSnapshot">The event, snapshot, state or record type used by the operation.</typeparam>
    /// <returns>The typed result of the event-source operation.</returns>
    ValueTask<ICollection<EventStreamReadModel>> LoadActorEventStreamAsync<TState, TSnapshot>(long eventStreamId)
        where TState : IActorState<TState>
        where TSnapshot : IEvent;
}
