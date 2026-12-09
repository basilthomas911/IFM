using TomasAI.IFM.Application.EventSourcing;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayRequiredProjectionPostgresTests
{
    sealed class DedicatedPostgresFactAttribute : FactAttribute
    {
        public DedicatedPostgresFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_REQUIRED_PROJECTION_TEST_CONNECTION") is not { Length: > 0 })
                Skip = "Requires a newly provisioned isolated required-projection audit database.";
        }
    }

    [DedicatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task OriginalSourceExactDispositionOutboxAndPinnedFenceAreReadWithoutRepairs()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        var raw = Environment.GetEnvironmentVariable("IFM_REQUIRED_PROJECTION_TEST_CONNECTION")!;
        var identity = new NpgsqlConnectionStringBuilder(raw);
        Assert.Equal("127.0.0.1", identity.Host);
        Assert.Equal(15432, identity.Port);
        Assert.StartsWith("ifm_backtest_required_projection_", identity.Database);
        var setup = new DbConnectionSettings();
        setup.Add(EventSourceActorDbContext.EventSourceActorDbConnection, raw, "System.Data.Postgres");
        await new EventSourceSchemaDb(setup, NullLogger<DbProvider>.Instance).CreateAllAsync();
        await using var database = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(raw);
        await database.OpenAsync();
        var original = new BrokerAccountOperationAppliedEvent { Id = Guid.NewGuid(), CommandId = Guid.NewGuid() };
        var requirement = ((IRequireDurableProjection)original).RequiredProjection;
        var write = EventWriteIdentityRegistry.Default.GetIdentity(original.GetType());
        var payload = EventLogMessagePackCodec.Shared.Serialize(original);
        await using var name = new NpgsqlCommand("INSERT INTO event_name_id(eventname,eventtypename) VALUES($1,$2) RETURNING eventnameid", database);
        name.Parameters.AddWithValue(write.EventName); name.Parameters.AddWithValue(write.EventTypeName);
        var nameId = Convert.ToInt32(await name.ExecuteScalarAsync());
        async Task<long> Append(int version)
        {
            await using var command = new NpgsqlCommand("INSERT INTO event_log(eventstreamid,eventnameid,streamversion,eventpayload,commandid,eventtimestamp) VALUES(9001,$1,$2,$3,$4,'2026-11-04T14:33:00Z') RETURNING eventversion", database);
            command.Parameters.AddWithValue(nameId); command.Parameters.AddWithValue((long)version);
            command.Parameters.AddWithValue(payload); command.Parameters.AddWithValue(original.CommandId);
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }
        await using var stream = new NpgsqlCommand("INSERT INTO event_stream_id(eventstreamid,eventstream,currentversion) VALUES(9001,'Synthetic.RequiredProjection.Owner',2)", database);
        await stream.ExecuteNonQueryAsync();
        var eventId = await Append(1);
        var settings = new DbConnectionSettings();
        settings.Add(EventSourceActorDbContext.EventSourceActorDbConnection,
            new NpgsqlConnectionStringBuilder(raw) { Options = "-c default_transaction_read_only=on -c statement_timeout=1500" }.ConnectionString,
            "System.Data.Postgres");
        var factory = Substitute.For<IDbContextFactory>();
        var observerSettings = new DbConnectionSettings().Add(TomasAI.IFM.Application.Storage.TradeDb.TradeDbContext.TradeDbConnection,
            new NpgsqlConnectionStringBuilder(raw) { Options = "-c default_transaction_read_only=on" }.ConnectionString, "System.Data.Postgres");
        var observer = TomasAI.IFM.Application.Storage.TradeDb.TradeDbContextExtensions.CreateObserver(observerSettings, factory,
            Substitute.For<TomasAI.IFM.Framework.SequenceId.ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance, TimeProvider.System,
            new PostgresQueryTimeout(TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(1500)));
        // Exercise the actual NativeTransaction primitive rather than reflecting its configuration fields.
        var nativeMethod = typeof(TomasAI.IFM.Application.Storage.TradeDb.TradeDbContextExtensions).GetMethod("NativeTransaction",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var native = Assert.IsType<PostgresEventTransaction>(nativeMethod.Invoke(null, [observer]));
        var limits = await native.ExecuteReadOnlySnapshotAsync(async (transaction, token) => new[]
        {
            (string)(await transaction.ScalarAsync("SHOW statement_timeout", [], token))!,
            (string)(await transaction.ScalarAsync("SHOW lock_timeout", [], token))!,
            (string)(await transaction.ScalarAsync("SHOW transaction_read_only", [], token))!,
            (string)(await transaction.ScalarAsync("SHOW transaction_isolation", [], token))!
        });
        Assert.Equal(new[] { "1500ms", "1500ms", "on", "repeatable read" }, limits);
        var source = new EventSourceActorDbContext(settings, factory, NullLogger<DbProvider>.Instance);
        await using var sourceDisposal = (IAsyncDisposable)source;
        factory.ActorEventSourceDb.Returns(source);
        var plan = new SupervisorProjectionContractPlan([new(requirement.ActorName, requirement.ProjectorName,
            original.GetType(), true, EventProjectionIdempotencyStrategy.NaturalKeyMutation, true)], []);
        var audit = new ReplayRequiredProjectionReconciliation(source, () => plan);
        var missing = await audit.CaptureAsync(default);
        Assert.False(missing.Summary.Reconciled); Assert.Equal(1, missing.Summary.MissingDispositions);
        var mapped = Assert.Single(await source.ReadRequiredProjectionAuditPageAsync(0, long.MaxValue, 128, default));
        Assert.Equal(payload, mapped.Source.EventData); Assert.Equal(original.CommandId, mapped.Source.CommandId);
        Assert.Equal(eventId, mapped.Source.EventVersion); Assert.Equal(9001, mapped.Source.EventStreamId);
        await using var marker = new NpgsqlCommand("""
            INSERT INTO event_projector_state(eventid,actorname,projectorname,isreplay,attemptnumber,outcome,stage,
              createdtimestamp,updatedtimestamp,eventstreamid,sourceeventname,streamversion)
            VALUES($1,$2,$3,false,0,'Processing','ApplyProjection','2026-11-04T14:33:00Z','2026-11-04T14:33:00Z',9001,$4,1)
            """, database);
        marker.Parameters.AddWithValue(eventId); marker.Parameters.AddWithValue(requirement.ActorName);
        marker.Parameters.AddWithValue(requirement.ProjectorName); marker.Parameters.AddWithValue(write.EventName);
        await marker.ExecuteNonQueryAsync();
        Assert.False((await audit.CaptureAsync(default)).Summary.Reconciled);
        await using var checkpoint = new NpgsqlCommand("INSERT INTO event_projector_stream_checkpoint(projectorname,eventstreamid,lastappliedstreamversion,lastappliedeventid,revision) VALUES($1,9001,999,999,8)", database);
        checkpoint.Parameters.AddWithValue(requirement.ProjectorName); await checkpoint.ExecuteNonQueryAsync();
        // Even a higher checkpoint cannot terminalize the exact still-Processing source obligation.
        Assert.Equal(1, (await audit.CaptureAsync(default)).Summary.UnresolvedDispositions);
        async Task Set(string outcome, string stage, long version = 1)
        {
            await using var command = new NpgsqlCommand("UPDATE event_projector_state SET outcome=$1,stage=$2,revision=4,streamversion=$3 WHERE eventid=$4", database);
            command.Parameters.AddWithValue(outcome); command.Parameters.AddWithValue(stage);
            command.Parameters.AddWithValue(version); command.Parameters.AddWithValue(eventId);
            await command.ExecuteNonQueryAsync();
        }
        await Set("Completed", "Completed");
        Assert.True((await audit.CaptureAsync(default)).Summary.Reconciled);
        await using var outbox = new NpgsqlCommand("""
            INSERT INTO event_projector_outbox(projectorname,eventid,effectkind,messageid,eventtypename,eventpayload,status)
            VALUES($1,$2,'Completed','required-projection-test-message',$3,$4,'Pending')
            """, database);
        outbox.Parameters.AddWithValue(requirement.ProjectorName); outbox.Parameters.AddWithValue(eventId);
        outbox.Parameters.AddWithValue(write.EventTypeName); outbox.Parameters.AddWithValue(payload);
        await outbox.ExecuteNonQueryAsync();
        var pending = await audit.CaptureAsync(default);
        Assert.False(pending.Summary.Reconciled); Assert.Equal(1, pending.Summary.UnpublishedOutbox);
        await using var publish = new NpgsqlCommand("UPDATE event_projector_outbox SET status='Published' WHERE eventid=$1", database);
        publish.Parameters.AddWithValue(eventId); await publish.ExecuteNonQueryAsync();
        await Set("Superseded", "Completed");
        Assert.True((await audit.CaptureAsync(default)).Summary.Reconciled);
        await Set("Failed", "Completed");
        Assert.Equal(1, (await audit.CaptureAsync(default)).Summary.FailedDispositions);
        await Set("Completed", "Completed", 2);
        Assert.Equal(1, (await audit.CaptureAsync(default)).Summary.IdentityMismatches);
        await Set("Completed", "Completed");
        var later = await Append(2);
        Assert.True(later > eventId);
        var pinned = await source.ReadRequiredProjectionAuditPageAsync(0, eventId, 128, default);
        Assert.Equal(eventId, Assert.Single(pinned).Source.EventVersion);
        Assert.Equal(eventId, pinned[0].SourceFence);
        var all = await audit.CaptureAsync(default);
        Assert.False(all.Summary.Reconciled); Assert.Equal(1, all.Summary.MissingDispositions);
        // Reading cannot advance the newly missing obligation or acknowledge any outbox.
        Assert.Equal(1, (await audit.CaptureAsync(default)).Summary.MissingDispositions);
    }
}
