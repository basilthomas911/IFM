using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventSourcing.Projections.BrokerAccount;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Command.EventProjector;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Query.Model;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;
using Xunit;

namespace TomasAI.IFM.Domain.BrokerAccount.IntegrationTests;

/// <summary>Real owner, source append, target writer and durable PG state; only actor transport is substituted.</summary>
public sealed class BrokerAccountDurableRecoveryTests
{
    [Fact]
    public async Task Actual_account_projection_recovers_after_target_commit_and_stale_replay_preserves_newer_revision()
    {
        await using var resources = new OwnedFixture();
        await resources.Storage.InitializeAsync();
        var db = resources.Storage.ActorEventDb;
        await using var connection = new NpgsqlConnection(resources.Storage.ConnectionString);
        await connection.OpenAsync();
        await using (var schema = new NpgsqlCommand("""
            CREATE SCHEMA trade;
            CREATE TABLE trade.broker_account_read_model(account_alias text,revision bigint,account_definition bytea,
                PRIMARY KEY(account_alias,revision));
            """, connection)) await schema.ExecuteNonQueryAsync();
        var provider = new NpgsqlConnectionStringBuilder(resources.Storage.ConnectionString) { Username = "", Password = "" };
        var trade = new TradeDbContext(new DbConnectionSettings().Add("TradeDbConnection", provider.ConnectionString,
            "System.Data.Postgres"), Substitute.For<IDbContextFactory>(), Substitute.For<ISequenceIdGenerator>(),
            NullLogger<DbProvider>.Instance);
        var writer = new BrokerAccountProjectionService(trade.DbReader, trade.DbWriter, isDevelopment: false);
        var accountId = new BrokerAccountId("ISOLATED-DURABLE-RECOVERY");
        var stream = "BrokerAccount/" + accountId.Format();
        var command = Guid.NewGuid();
        var initial = new BrokerAccountDefinition
        {
            Id = accountId, Revision = 1, Environment = BrokerEnvironment.Emulator,
            QualificationStatus = BrokerAccountQualificationStatus.Accepted, Gate = BrokerAccountOperationalGate.Open
        };
        var latest = initial with { Revision = 2, Gate = BrokerAccountOperationalGate.Closed };
        var originals = new[] { Source(initial), Source(latest) };
        foreach (var source in originals) MessageOrigins.Capture(source, TimeProvider.System);
        var persisted = await db.SaveEventsAsync(stream, command, new DomainEventCollection(originals));
        var sources = persisted.Cast<BrokerAccountOperationAppliedEvent>().ToArray();
        var bytes = sources.Select(source => MessagePackSerializer.Serialize(source)).ToArray();
        var queue = Substitute.For<IDurableReplayQueue>();
        var context = Substitute.For<ICommandActorContext>();
        var options = new EventProjectorReliabilityOptions
        {
            FencedExecutionEnabled = true, TransactionalOutboxEnabled = true,
            InitialReplayDelay = TimeSpan.FromMilliseconds(1), OutboxPollingInterval = TimeSpan.FromMilliseconds(25),
            DurableProjectorAllowlist = ["BrokerAccountEventProjector"]
        };
        BrokerAccountEventProjector Projector(IBrokerAccountProjectionWriter target) => new(target, queue, db,
            NullLogger<BrokerAccountEventProjector>.Instance, Substitute.For<ITradeBroker>(),
            Substitute.For<IActorService>(), options);
        await using (var failed = Projector(new FailOnceAfterCommit(writer)))
        {
            await failed.StartAsync(context);
            await Assert.ThrowsAsync<IOException>(() => failed.ProcessDomainEventAsync(sources[0]).AsTask());
            var state = await db.GetEventProjectorExecutionStateAsync(new(sources[0].EventId, failed.ProjectorName));
            Assert.Equal(EventProjectorOutcomeType.Retrying, state!.Outcome);
            Assert.Null(state.ExecutionToken);
            Assert.Equal(initial, await writer.GetAsync(accountId));
        }
        await Task.Delay(20); // Exceeds explicit 1ms test retry policy.
        await using (var recovered = Projector(writer))
        {
            await recovered.StartAsync(context);
            await recovered.ProcessDomainEventAsync(sources[0]);
            await recovered.ProcessDomainEventAsync(sources[1]);
            // Replaying the earlier source does not reapply its target or rewind the later account.
            await recovered.ProcessDomainEventAsync(sources[0]);
            Assert.Equal(latest, await writer.GetAsync(accountId));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await PendingPublicationsAsync() != 0) await Task.Delay(10, timeout.Token);
            foreach (var source in sources)
            {
                var state = await db.GetEventProjectorExecutionStateAsync(new(source.EventId, recovered.ProjectorName));
                Assert.Equal(EventProjectorOutcomeType.Completed, state!.Outcome);
                Assert.Null(state.ExecutionToken);
            }
        }
        // Independent fresh writer and stale direct target replay also preserve highest business revision.
        await writer.ProjectAsync(initial);
        Assert.Equal(latest, await writer.GetAsync(accountId));
        for (var index = 0; index < sources.Length; index++)
            Assert.Equal(bytes[index], MessagePackSerializer.Serialize(sources[index]));
        await using var history = new NpgsqlCommand("SELECT count(*) FROM trade.broker_account_read_model", connection);
        Assert.Equal(2L, await history.ExecuteScalarAsync());

        BrokerAccountOperationAppliedEvent Source(BrokerAccountDefinition definition) => new()
        {
            Id = Guid.NewGuid(), CommandId = command, EntityId = accountId, AggregateId = stream,
            Subject = new(ActorType.Event, BrokerAccountChangedEvent.Actor, BrokerAccountOperationAppliedEvent.Verb, accountId.Format()),
            EventSource = "IsolatedIntegration", ReceivedOn = DateTime.UtcNow,
            BrokerAccountDefinition = definition, Operation = BrokerAccountOperation.RecordBrokerAccountSnapshot
        };
        async Task<long> PendingPublicationsAsync()
        {
            await using var pending = new NpgsqlCommand("SELECT count(*) FROM event_projector_outbox WHERE status NOT IN ('Published')", connection);
            return (long)(await pending.ExecuteScalarAsync())!;
        }
    }

    sealed class FailOnceAfterCommit(IBrokerAccountProjectionWriter writer) : IBrokerAccountProjectionWriter
    {
        int attempts;
        public async ValueTask ProjectAsync(BrokerAccountDefinition definition, CancellationToken cancellationToken = default)
        {
            await writer.ProjectAsync(definition, cancellationToken);
            if (Interlocked.Increment(ref attempts) == 1) throw new IOException("Injected after actual target commit");
        }
    }
    sealed class OwnedFixture : IAsyncDisposable
    {
        public EventSourceActorSnapshotRangeFixture Storage { get; } = new();
        public async ValueTask DisposeAsync() => await Storage.DisposeAsync();
    }
}
