using System.Collections.Concurrent;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Framework.Caching;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.EventSourceDb;

public sealed partial class EventSourceActorDbContext
{
    readonly IScopedDbConnectionSettings? scopedSettings;
    readonly EventLogPersistenceOptions persistenceOptions;
    readonly PersistenceState? defaultPersistence;
    PersistenceState CurrentPersistence
    {
        get
        {
            if (scopedSettings is null) return defaultPersistence!;
            var scope = scopedSettings.RequireScope();
            return scope.GetOrCreateState(this, () => CreatePersistence(scope.Settings, CaptureRepositorySnapshot(), scope.SelectBusinessClock(configuredBusinessClock)));
        }
    }
    ref Action<string, DomainEventCollection, IReadOnlyList<EsDailyCommittedEventAssignment>>? committedObserver
        => ref CurrentPersistence.CommittedObserver;
    internal BoundedAsyncCache<string, long> _streamIdentities => CurrentPersistence.StreamIdentities;
    internal Func<string, CancellationToken, Task<long>> _streamIdentityLoader => CurrentPersistence.StreamIdentityLoader;
    internal ConcurrentDictionary<string, EventNameIdReadModel> _eventNameIdCache => CurrentPersistence.EventNames;
    internal ConcurrentDictionary<string, AtomicPreparationLane> _atomicPreparationLanes => CurrentPersistence.PreparationLanes;
    internal Lazy<ICommandAuditWriter> _commandAuditWriter => CurrentPersistence.CommandAuditWriter;
    Lazy<IEventLogAppender> _eventLogAppender => CurrentPersistence.EventLogAppender;
    Lazy<IPostgresEventTransaction> _aggregateCheckpointTransactions => CurrentPersistence.AggregateTransactions;
    internal Lazy<IEventLogAppender> _atomicCommandEventAppender => CurrentPersistence.AtomicAppender;

    PersistenceState CreatePersistence(IDbConnectionSettings settings, IObjectRepository repository, TimeProvider? scopedClock = null)
    {
        var connection = settings[EventSourceActorDbConnection].ConnectionString;
        return new PersistenceState
        {
            StreamIdentityLoader = async (stream, token) =>
            {
                if (scopedSettings is null)
                {
                    var legacy = await this.InsertEventStreamAsync(stream, token).ConfigureAwait(false);
                    if (legacy <= 0) throw new InvalidOperationException("PostgreSQL returned an invalid stream identity.");
                    return legacy;
                }
                // Cache loads can outlive a canceled waiter; both commands keep
                // the captured original database rather than consulting a successor.
                var found = await repository.Use($"{nameof(EventSourceActorDbSql)}.{nameof(EventSourceActorDbSql.GetEventStreamId)}", EventSourceActorDbSql.GetEventStreamId)
                    .SetParameters(new GetEventStreamId(stream)).ExecuteSingleAsync(MapToEventStreamId, token).ConfigureAwait(false);
                if (found is not null) return found.EventStreamId;
                var id = await repository.Use($"{nameof(EventSourceActorDbSql)}.{nameof(EventSourceActorDbSql.InsertEventStreamId)}", EventSourceActorDbSql.InsertEventStreamId)
                    .SetParameters(new InsertEventStreamId(stream)).ExecuteScalarAsync(MapToLong, token).ConfigureAwait(false);
                if (id <= 0) throw new InvalidOperationException("PostgreSQL returned an invalid stream identity.");
                return id;
            },
            CommandAuditWriter = new(() => new PostgresCommandAuditWriter(connection, _commandAuditOptions), LazyThreadSafetyMode.ExecutionAndPublication),
            EventLogAppender = new(() => this.CreateEventLogAppender(connection, persistenceOptions), LazyThreadSafetyMode.ExecutionAndPublication),
            AtomicAppender = new(() => new BinaryCopyEventLogAppender(connection, persistenceOptions.UseLz4Compression, persistenceOptions), LazyThreadSafetyMode.ExecutionAndPublication),
            AggregateTransactions = new(() => new PostgresEventTransaction(settings, persistenceOptions, timeProvider: scopedClock ?? _businessClock), LazyThreadSafetyMode.ExecutionAndPublication)
        };
    }
    sealed class PersistenceState : IAsyncDisposable
    {
        internal Action<string, DomainEventCollection, IReadOnlyList<EsDailyCommittedEventAssignment>>? CommittedObserver;
        internal readonly BoundedAsyncCache<string, long> StreamIdentities = new();
        internal readonly ConcurrentDictionary<string, EventNameIdReadModel> EventNames = new(StringComparer.Ordinal);
        internal readonly ConcurrentDictionary<string, AtomicPreparationLane> PreparationLanes = new(StringComparer.Ordinal);
        internal Func<string, CancellationToken, Task<long>> StreamIdentityLoader = null!;
        internal Lazy<ICommandAuditWriter> CommandAuditWriter = null!;
        internal Lazy<IEventLogAppender> EventLogAppender = null!;
        internal Lazy<IEventLogAppender> AtomicAppender = null!;
        internal Lazy<IPostgresEventTransaction> AggregateTransactions = null!;
        public async ValueTask DisposeAsync()
        {
            foreach (var lane in PreparationLanes.Values)
                lock (lane.Sync) if (lane.Users != 0) throw new InvalidOperationException("STORAGE.SCOPE.PREPARATION_STILL_OWNED");
            await StreamIdentities.DisposeAsync().ConfigureAwait(false);
            if (CommandAuditWriter.IsValueCreated) await CommandAuditWriter.Value.DisposeAsync().ConfigureAwait(false);
            if (EventLogAppender.IsValueCreated) await EventLogAppender.Value.DisposeAsync().ConfigureAwait(false);
            if (AtomicAppender.IsValueCreated) await AtomicAppender.Value.DisposeAsync().ConfigureAwait(false);
        }
    }
}
