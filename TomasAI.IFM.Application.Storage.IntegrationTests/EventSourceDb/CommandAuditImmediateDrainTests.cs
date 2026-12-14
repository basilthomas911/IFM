using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using Npgsql;
using TomasAI.IFM.Application.EventSourcing.Persistence.Command;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Framework.Storage.Postgres;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

[Collection(FrameworkStorage.Postgres.PostgresStorageProviderCollection.Name)]
public sealed class CommandAuditImmediateDrainTests(FrameworkStorage.Postgres.PostgresStorageProviderFixture fixture)
{
    readonly CommandAuditMessagePackCodec codec = new();

    string BaseConnectionString()
    {
        var builder = new NpgsqlConnectionStringBuilder(fixture.Repository.ConnectionString);
        builder.Remove("Username"); builder.Remove("Password");
        return builder.ConnectionString;
    }

    NpgsqlConnection Connection() => new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(BaseConnectionString());

    CommandAuditEnvelope Envelope(int value = 1)
        => CommandAuditPreparation.Create(CommandAuditPersistenceTests.TestCommand.Create(Guid.NewGuid(), value), codec);

    async Task DeleteAsync(IEnumerable<CommandAuditEnvelope> envelopes)
    {
        await using var connection = Connection(); await connection.OpenAsync();
        await using var command = new NpgsqlCommand("DELETE FROM command_log WHERE commandid=ANY($1)", connection);
        command.Parameters.AddWithValue(envelopes.Select(value => value.CommandId).ToArray()); await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public void Existing_window_and_batch_capacity_remain_the_default()
    {
        var options = new CommandAuditPersistenceOptions().Validate();
        Assert.False(options.DrainOnlyAvailableCommands); Assert.Equal(64, options.MaximumCommandsPerBatch);
        Assert.Equal(CommandAuditWriteMode.WindowedMessagePack, options.WriteMode);
        Assert.Equal(TimeSpan.FromMilliseconds(1), options.MaximumOldestRequestDelay);
    }

    [Fact]
    public void Disabled_diagnostic_instrument_does_not_start_a_physical_clock_scope()
    {
        using var meter = new Meter("Qualification.UnobservedCommandAudit");
        Assert.Equal(0, CommandAuditPersistenceMetrics.Start(meter.CreateHistogram<double>("unobserved")));
    }

    [Fact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Immediate_collection_does_not_wait_for_the_configured_long_window()
    {
        var envelope = Envelope();
        try
        {
            await using var writer = new PostgresCommandAuditWriter(BaseConnectionString(), new()
            { DrainOnlyAvailableCommands = true, MaximumOldestRequestDelay = TimeSpan.FromMinutes(1) });
            Assert.True((await writer.ReserveAsync(envelope).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Accepted);
        }
        finally { await DeleteAsync([envelope]); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    [Trait("Category", "PostgresIntegration")]
    public async Task Throwing_diagnostic_listeners_cannot_strand_or_change_original_durable_results(bool immediate)
    {
        var failuresBefore = CommandAuditPersistenceMetrics.ListenerFailures;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, observer) =>
        {
            if (instrument.Meter.Name == CommandAuditPersistenceMetrics.MeterName) observer.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, _, _, _) => throw new IOException("Deliberately broken diagnostic observer"));
        listener.SetMeasurementEventCallback<long>((_, _, _, _) => throw new IOException("Deliberately broken batch observer"));
        listener.Start();
        var envelope = Envelope();
        try
        {
            await using var writer = new PostgresCommandAuditWriter(BaseConnectionString(), new() { DrainOnlyAvailableCommands = immediate });
            Assert.True((await writer.ReserveAsync(envelope).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Accepted);
            Assert.False((await writer.ReserveAsync(envelope).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Accepted);
            var command = (CommandAuditPersistenceTests.TestCommand)codec.Deserialize(typeof(CommandAuditPersistenceTests.TestCommand), envelope.Payload.Bytes, 1, 1);
            await Assert.ThrowsAsync<CommandAuditPayloadConflictException>(() => writer.ReserveAsync(
                envelope with { Payload = codec.Serialize(command with { Value = 999 }) }).AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
            await using var connection = Connection(); await connection.OpenAsync();
            await using var read = new NpgsqlCommand("SELECT commandpayload,commandpayloadsha256 FROM command_log WHERE commandid=$1", connection);
            read.Parameters.AddWithValue(envelope.CommandId); await using var row = await read.ExecuteReaderAsync(); Assert.True(await row.ReadAsync());
            Assert.Equal(envelope.Payload.Bytes, row.GetFieldValue<byte[]>(0)); Assert.Equal(envelope.Payload.Sha256, row.GetFieldValue<byte[]>(1));
            Assert.True(CommandAuditPersistenceMetrics.ListenerFailures > failuresBefore);
        }
        finally { await DeleteAsync([envelope]); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    [Trait("Category", "PostgresIntegration")]
    public async Task Both_collection_modes_preserve_original_payload_metadata_duplicates_and_conflicts(bool immediate)
    {
        var envelope = Envelope();
        try
        {
            await using var writer = new PostgresCommandAuditWriter(BaseConnectionString(), new() { DrainOnlyAvailableCommands = immediate });
            Assert.True((await writer.ReserveAsync(envelope)).Accepted);
            Assert.False((await writer.ReserveAsync(envelope)).Accepted);
            var command = (CommandAuditPersistenceTests.TestCommand)codec.Deserialize(typeof(CommandAuditPersistenceTests.TestCommand), envelope.Payload.Bytes, 1, 1);
            var altered = envelope with { Payload = codec.Serialize(command with { Value = 999 }) };
            await Assert.ThrowsAsync<CommandAuditPayloadConflictException>(() => writer.ReserveAsync(altered).AsTask());
            await using var connection = Connection(); await connection.OpenAsync();
            await using var read = new NpgsqlCommand("SELECT commandpayload,commandpayloadsha256,streamid,commandname,commandpayloadformat,commandpayloadversion FROM command_log WHERE commandid=$1", connection);
            read.Parameters.AddWithValue(envelope.CommandId); await using var row = await read.ExecuteReaderAsync(); Assert.True(await row.ReadAsync());
            var bytes = row.GetFieldValue<byte[]>(0); Assert.Equal(envelope.Payload.Bytes, bytes);
            Assert.Equal(SHA256.HashData(bytes), row.GetFieldValue<byte[]>(1)); Assert.Equal(envelope.StreamId, row.GetString(2));
            Assert.Equal(envelope.CommandName, row.GetString(3)); Assert.Equal((short)envelope.Payload.Format, row.GetInt16(4)); Assert.Equal(envelope.Payload.Version, row.GetInt32(5));
            Assert.False(await row.ReadAsync());
        }
        finally { await DeleteAsync([envelope]); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    [Trait("Category", "PostgresIntegration")]
    public async Task Queued_fanout_retains_every_row_and_respects_command_and_byte_batch_limits(bool immediate)
    {
        var gate = Envelope(); var envelopes = Enumerable.Range(0, 129).Select(_ => Envelope()).ToArray();
        try
        {
            await using var locked = Connection(); await locked.OpenAsync(); await using var transaction = await locked.BeginTransactionAsync();
            // A genuine uncommitted conflicting key holds the first writer SQL request;
            // all subsequent inputs are queued before releasing that owning transaction.
            await using (var seed = new NpgsqlCommand("INSERT INTO command_log(commandid,streamid,actorname,commandname,commandtimestamp,commandstatus,commanddata) VALUES($1,'fixture','fixture','fixture','fixture','InProgress','')", locked, transaction))
            { seed.Parameters.AddWithValue(gate.CommandId); await seed.ExecuteNonQueryAsync(); }
            var maximumBytes = envelopes[0].PayloadBytes * 3 - 1;
            await using var writer = new PostgresCommandAuditWriter(BaseConnectionString(), new()
            { DrainOnlyAvailableCommands = immediate, MaximumCommandsPerBatch = 64, MaximumBatchBytes = maximumBytes });
            var blocked = writer.ReserveAsync(gate).AsTask();
            var requests = envelopes.Select(value => writer.ReserveAsync(value).AsTask()).ToArray();
            await transaction.CommitAsync(); Assert.False((await blocked.WaitAsync(TimeSpan.FromSeconds(20))).Accepted);
            Assert.All(await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(20)), value => Assert.True(value.Accepted));
            await using var connection = Connection(); await connection.OpenAsync();
            await using var read = new NpgsqlCommand("SELECT xmin::text,count(*),sum(octet_length(commandpayload)) FROM command_log WHERE commandid=ANY($1) GROUP BY xmin::text", connection);
            read.Parameters.AddWithValue(envelopes.Select(value => value.CommandId).ToArray()); await using var rows = await read.ExecuteReaderAsync();
            long count = 0; var grouped = false;
            while (await rows.ReadAsync())
            {
                var commands = rows.GetInt64(1); count += commands; grouped |= commands > 1;
                Assert.InRange(commands, 1, 64); Assert.InRange(rows.GetInt64(2), 1, maximumBytes);
            }
            Assert.Equal(envelopes.Length, count); Assert.True(grouped, "Already-queued inputs must retain bounded group commit, not degenerate into capacity one.");
        }
        finally { await DeleteAsync(envelopes.Append(gate)); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    [Trait("Category", "PostgresIntegration")]
    public async Task Disposal_joins_all_already_queued_durable_reservations(bool immediate)
    {
        var envelopes = Enumerable.Range(0, 32).Select(_ => Envelope()).ToArray();
        try
        {
            var writer = new PostgresCommandAuditWriter(BaseConnectionString(), new() { DrainOnlyAvailableCommands = immediate });
            var pending = envelopes.Select(value => writer.ReserveAsync(value).AsTask()).ToArray();
            await writer.DisposeAsync(); Assert.All(await Task.WhenAll(pending), value => Assert.True(value.Accepted));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => writer.ReserveAsync(Envelope()).AsTask());
        }
        finally { await DeleteAsync(envelopes); }
    }
}
