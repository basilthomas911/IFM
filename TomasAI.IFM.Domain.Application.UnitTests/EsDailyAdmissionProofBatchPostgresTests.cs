using System.Globalization;
using System.Text.Json;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Original immutable receipt/audit bytes restored only into a fresh,
/// explicitly opted-in Backtesting fixture. Session state is the separate unit
/// fixture seam; receipt reads, mapping, decoding and admission are production.</summary>
public sealed class EsDailyAdmissionProofBatchPostgresTests
{
    sealed class PairPostgresFactAttribute : FactAttribute
    {
        public PairPostgresFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_POSTGRES_INDICATOR_PAIR_TEST_CONNECTION") is not { Length: > 0 })
                Skip = "Requires a dedicated fresh Backtesting indicator-pair PostgreSQL fixture.";
        }
    }

    sealed class PairPostgresTheoryAttribute : TheoryAttribute
    {
        public PairPostgresTheoryAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_POSTGRES_INDICATOR_PAIR_TEST_CONNECTION") is not { Length: > 0 })
                Skip = "Requires a dedicated fresh Backtesting indicator-pair PostgreSQL fixture.";
        }
    }

    [PairPostgresFact]
    public async Task Exact_pair_maps_original_bytes_and_owners_in_either_order_and_roundtripped_command_qualifies()
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var fixture = await Database.CreateAsync(original);
        var rows = original.OriginalRows;
        var actual = await fixture.Source.ReadEventLogOwnershipPairAsync(rows[1].Event.EventVersion, rows[0].Event.EventVersion, default);
        Assert.Equal(rows.Select(value => value.Event.EventVersion).Order(), actual.Select(value => value.Event.EventVersion));
        foreach (var expected in rows)
        {
            var row = Assert.Single(actual, value => value.Event.EventVersion == expected.Event.EventVersion);
            Assert.Equal(expected.Event.EventData, row.Event.EventData);
            Assert.Equal(expected.Event.CommandId, row.Event.CommandId);
            Assert.Equal(expected.Event.StreamVersion, row.Event.StreamVersion);
            Assert.Equal(expected.Event.Origin, row.Event.Origin);
            Assert.Equal(expected.OwnerStreamId, row.OwnerStreamId);
            Assert.Equal(expected.OwnerStream, row.OwnerStream);
            Assert.Equal(EventLogMessagePackCodec.Shared.Serialize(expected.Event.ToDomainEvent()!), EventLogMessagePackCodec.Shared.Serialize(row.Event.ToDomainEvent()!));
        }
        var command = MessagePackSerializer.Deserialize<ObserveEsDailyFramesCommand>(MessagePackSerializer.Serialize(original.Command));
        Assert.Null(await original.Admission(fixture.Source).SourceRejectionAsync(command, default));
        Assert.Single(await fixture.Source.ReadEventLogOwnershipPairAsync(rows[0].Event.EventVersion, rows[0].Event.EventVersion, default));
        Assert.Empty(await fixture.Source.ReadEventLogOwnershipPairAsync(long.MaxValue, long.MaxValue - 1, default));
    }

    [PairPostgresTheory]
    [InlineData("missing-ema")]
    [InlineData("missing-atr")]
    [InlineData("wrong-value")]
    [InlineData("wrong-type")]
    public async Task Missing_or_changed_source_is_rejected_after_a_previous_success(string fault)
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var fixture = await Database.CreateAsync(original);
        var admission = original.Admission(fixture.Source);
        Assert.Null(await admission.SourceRejectionAsync(original.Command, default));
        var ema = original.OriginalRows[0].Event; var atr = original.OriginalRows[1].Event;
        if (fault is "missing-ema" or "missing-atr")
            await fixture.SqlAsync("DELETE FROM event_log WHERE eventversion=$1", fault == "missing-ema" ? ema.EventVersion : atr.EventVersion);
        else if (fault == "wrong-type")
            await fixture.SqlAsync("UPDATE event_log SET eventnameid=(SELECT eventnameid FROM event_log WHERE eventversion=$1),eventpayload=$2 WHERE eventversion=$3", ema.EventVersion, ema.EventData, atr.EventVersion);
        else
        {
            var value = (FuturesAtrSignalGeneratedEvent)atr.ToDomainEvent()!;
            await fixture.SqlAsync("UPDATE event_log SET eventpayload=$1 WHERE eventversion=$2", EventLogMessagePackCodec.Shared.Serialize(value with
                { FuturesAtrSignal = value.FuturesAtrSignal with { AtrValue = value.FuturesAtrSignal.AtrValue + 1 } }), atr.EventVersion);
        }
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_MISMATCH", await admission.SourceRejectionAsync(original.Command, default));
    }

    [PairPostgresTheory]
    [InlineData("missing-owner")]
    [InlineData("foreign-owner")]
    [InlineData("foreign-stream-id")]
    public async Task Fresh_joined_owner_identity_cannot_be_replaced_by_prior_success(string fault)
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var fixture = await Database.CreateAsync(original);
        var admission = original.Admission(fixture.Source);
        Assert.Null(await admission.SourceRejectionAsync(original.Command, default));
        var row = original.OriginalRows[0];
        if (fault == "missing-owner") await fixture.SqlAsync("DELETE FROM event_stream_id WHERE eventstreamid=$1", row.Event.EventStreamId);
        else if (fault == "foreign-owner") await fixture.SqlAsync("UPDATE event_stream_id SET eventstream='Command.Foreign.Generate.X' WHERE eventstreamid=$1", row.Event.EventStreamId);
        else
        {
            await fixture.SqlAsync("INSERT INTO event_stream_id(eventstreamid,eventstream,currentversion) VALUES(999999,'Command.Foreign.Generate.X',1)");
            await fixture.SqlAsync("UPDATE event_log SET eventstreamid=999999 WHERE eventversion=$1", row.Event.EventVersion);
        }
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_OWNER_MISMATCH", await admission.SourceRejectionAsync(original.Command, default));
        if (fault == "missing-owner")
        {
            var actual = Assert.Single(await fixture.Source.ReadEventLogOwnershipPairAsync(row.Event.EventVersion, row.Event.EventVersion, default));
            Assert.Null(actual.OwnerStreamId); Assert.Null(actual.OwnerStream);
            Assert.Equal(row.Event.EventData, actual.Event.EventData); // LEFT JOIN never silently drops the source.
        }
    }

    [PairPostgresTheory]
    [InlineData("missing-audit")]
    [InlineData("corrupt-hash")]
    [InlineData("corrupt-payload")]
    public async Task Original_audit_proof_is_read_fresh_and_corruption_fails_closed(string fault)
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var fixture = await Database.CreateAsync(original);
        var admission = original.Admission(fixture.Source);
        Assert.Null(await admission.SourceRejectionAsync(original.Command, default));
        await fixture.SqlAsync(fault switch
        {
            "missing-audit" => "DELETE FROM command_log WHERE commandid=$1",
            "corrupt-hash" => "UPDATE command_log SET commandpayloadsha256=decode(repeat('00',32),'hex') WHERE commandid=$1",
            _ => "UPDATE command_log SET commandpayload=decode('010203','hex') WHERE commandid=$1"
        }, original.Audit!.CommandId);
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_LINEAGE_UNPROVEN", await admission.SourceRejectionAsync(original.Command, default));
    }

    [PairPostgresFact]
    public async Task Corrupt_original_event_binary_is_not_a_success_or_a_cached_receipt()
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var fixture = await Database.CreateAsync(original);
        var admission = original.Admission(fixture.Source);
        Assert.Null(await admission.SourceRejectionAsync(original.Command, default));
        await fixture.SqlAsync("UPDATE event_log SET eventpayload=decode('010203','hex') WHERE eventversion=$1", original.OriginalRows[0].Event.EventVersion);
        await Assert.ThrowsAnyAsync<Exception>(() => admission.SourceRejectionAsync(original.Command, default).AsTask());
    }

    [PairPostgresFact]
    public async Task Same_event_ids_in_two_new_database_scopes_never_share_owner_proof()
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var first = await Database.CreateAsync(original);
        await using var second = await Database.CreateAsync(original, second: true);
        Assert.NotEqual(first.Name, second.Name);
        Assert.Null(await original.Admission(first.Source).SourceRejectionAsync(original.Command, default));
        await second.SqlAsync("UPDATE event_stream_id SET eventstream='Command.Foreign.Generate.X' WHERE eventstreamid=$1", original.OriginalRows[0].Event.EventStreamId);
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_OWNER_MISMATCH", await original.Admission(second.Source).SourceRejectionAsync(original.Command, default));
        Assert.Null(await original.Admission(first.Source).SourceRejectionAsync(original.Command, default));
    }

    [PairPostgresFact]
    public async Task Owning_ambient_transaction_sees_uncommitted_owner_then_rollback_and_keeps_borrowed_connection_alive()
    {
        var original = new EsDailyAdmissionProofBatchTests.Fixture();
        await using var fixture = await Database.CreateAsync(original);
        var row = original.OriginalRows[0];
        var transaction = fixture.Source.BeginTransaction(); Assert.NotNull(transaction);
        try
        {
            await using var change = Assert.IsType<NpgsqlCommand>(fixture.Source.InTransaction());
            var borrowed = change.Connection!;
            change.CommandText = "UPDATE event_stream_id SET eventstream='Command.Uncommitted.Generate.X' WHERE eventstreamid=$1";
            change.Parameters.AddWithValue(row.Event.EventStreamId); Assert.Equal(1, await change.ExecuteNonQueryAsync());
            var inside = Assert.Single(await fixture.Source.ReadEventLogOwnershipPairAsync(row.Event.EventVersion, row.Event.EventVersion, default));
            Assert.Equal("Command.Uncommitted.Generate.X", inside.OwnerStream);
            Assert.Equal(System.Data.ConnectionState.Open, borrowed.State);
            await using var stillUsable = Assert.IsType<NpgsqlCommand>(fixture.Source.InTransaction());
            stillUsable.CommandText = "SELECT 1"; Assert.Equal(1, await stillUsable.ExecuteScalarAsync());
        }
        finally { transaction.Rollback(); }
        var after = Assert.Single(await fixture.Source.ReadEventLogOwnershipPairAsync(row.Event.EventVersion, row.Event.EventVersion, default));
        Assert.Equal(row.OwnerStream, after.OwnerStream);
        Assert.Null(await original.Admission(fixture.Source).SourceRejectionAsync(original.Command, default));
    }

    sealed class Database(NpgsqlConnection connection, EventSourceActorDbContext source) : IAsyncDisposable
    {
        internal string Name => connection.Database;
        internal EventSourceActorDbContext Source => source;
        internal static async Task<Database> CreateAsync(EsDailyAdmissionProofBatchTests.Fixture original, bool second = false)
        {
            Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
            var raw = Environment.GetEnvironmentVariable(second ? "IFM_POSTGRES_INDICATOR_PAIR_SECOND_TEST_CONNECTION" : "IFM_POSTGRES_INDICATOR_PAIR_TEST_CONNECTION");
            Assert.False(string.IsNullOrWhiteSpace(raw));
            var builder = new NpgsqlConnectionStringBuilder(raw);
            Assert.Equal("127.0.0.1", builder.Host); Assert.Equal(15432, builder.Port);
            Assert.StartsWith("ifm_backtest_indicator_pair_", builder.Database);
            using var key = JsonDocument.Parse(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY")!);
            builder.Username = key.RootElement.GetProperty("userid").GetString(); builder.Password = key.RootElement.GetProperty("password").GetString();
            Assert.Equal("ifm_backtest_runtime", builder.Username);
            var settings = new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection, raw!, "System.Data.Postgres");
            await new EventSourceSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync();
            var factory = Substitute.For<IDbContextFactory>();
            var source = new EventSourceActorDbContext(settings, factory, NullLogger<DbProvider>.Instance);
            factory.ActorEventSourceDb.Returns(source);
            var connection = new NpgsqlConnection(builder.ConnectionString); await connection.OpenAsync();
            var result = new Database(connection, source);
            try
            {
                // Only this dedicated class-owned, newly provisioned fixture is reset.
                await result.SqlAsync("TRUNCATE event_log,event_name_id,event_stream_id,command_log RESTART IDENTITY CASCADE");
                foreach (var row in original.OriginalRows)
                {
                    var value = row.Event;
                    await result.SqlAsync("INSERT INTO event_stream_id(eventstreamid,eventstream,currentversion) VALUES($1,$2,$3)", checked((int)value.EventStreamId), row.OwnerStream!, value.StreamVersion);
                    await result.SqlAsync("INSERT INTO event_name_id(eventname,eventtypename) VALUES($1,$2)", value.EventName, value.EventTypeName);
                    await result.SqlAsync("INSERT INTO event_log(eventstreamid,eventnameid,eventversion,streamversion,eventpayload,commandid,eventtimestamp,messageoriginjson) SELECT $1,eventnameid,$2,$3,$4,$5,$6,$7 FROM event_name_id WHERE eventname=$8", value.EventStreamId, value.EventVersion, value.StreamVersion, value.EventData, value.CommandId, value.EventTimestamp, (object?)MessageOriginJson.Serialize(value.Origin) ?? DBNull.Value, value.EventName);
                }
                var audit = original.Audit!;
                await result.SqlAsync("INSERT INTO command_log(commandid,streamid,actorname,commandname,commandtimestamp,commandstatus,commanddata,commandpayload,commandpayloadformat,commandpayloadversion,commandpayloadsha256,messageoriginjson) VALUES($1,$2,$3,$4,$5,'Completed',$6,$7,$8,$9,$10,$11)", audit.CommandId, audit.StreamId, audit.AggregateName.ToString(), audit.CommandName, audit.CommandTimestamp.ToString("O", CultureInfo.InvariantCulture), audit.CommandData, audit.CommandPayload!, audit.CommandPayloadFormat!.Value, audit.CommandPayloadVersion!.Value, audit.CommandPayloadSha256!, (object?)MessageOriginJson.Serialize(audit.Origin) ?? DBNull.Value);
                return result;
            }
            catch { await result.DisposeAsync(); throw; }
        }
        internal async Task SqlAsync(string sql, params object[] values)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            foreach (var value in values) command.Parameters.AddWithValue(value);
            await command.ExecuteNonQueryAsync();
        }
        public async ValueTask DisposeAsync() => await connection.DisposeAsync();
    }
}
