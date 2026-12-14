using System.Buffers;
using System.Security.Cryptography;
using MessagePack;
using Npgsql;
using TomasAI.IFM.Application.EventSourcing.Persistence.Command;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.Storage.IntegrationTests.TradePlanDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.EventModelActor;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

[Collection("PostgreSQL plan atomicity")]
public sealed class HistoricalItiCommandRetryTests(PostgresTradePlanFixture fixture)
{
    static readonly CommandAuditMessagePackCodec Codec = new();

    [Fact]
    public void Original_nineteen_field_November_audit_decodes_with_only_known_default_additions()
    {
        // Frozen original bytes, independently of today's serializer. Market data
        // and command identity only; no credentials, brokerage or mutable database.
        var bytes = Convert.FromBase64String("3AAT2SQ1NmU5ODQ5Yy1hYjEzLThhYzYtODhiYy0zMmNkYjliYmMwOWaUArdGdXR1cmVzSXRpU2lnbmFsQ29tbWFuZLhHZW5lcmF0ZUZ1dHVyZXNJdGlTaWduYWy7RVMyMDI2MTIxOC4yMDI2MTEwMS5Nb250aGx5wpOqRVMyMDI2MTIxOM4AC0pQA81OKwCqRVMyMDI2MTIxOM4AC0pnA9f/KFGNMGsFi9zLQLwRgAAAAADLQDkZmZmZmZrOAAtKUMDCwMLAwg==");
        var command = (GenerateFuturesItiSignalCommand)Codec.Deserialize(typeof(GenerateFuturesItiSignalCommand), bytes, 1, 1);
        Assert.Equal(7185.5, command.FuturesPrice);
        Assert.Equal(25.1, command.VixFuturesPrice);
        Assert.Equal(new DateOnly(2026, 11, 24), command.ValueDate);
        Assert.Equal(new DateOnly(2026, 11, 1), command.TimeFrameStartValueDate);
        Assert.True(Codec.MatchesStoredEncoding(command, bytes));
        Assert.False(Codec.MatchesStoredEncoding(command with { FuturesPrice = 7185.75 }, bytes));
        Assert.False(Codec.MatchesStoredEncoding(command with { SourceCaptureRequired = true }, bytes));
        Assert.False(Codec.MatchesStoredEncoding(command with { SourceEventId = Guid.NewGuid() }, bytes));
    }

    [Theory]
    [InlineData(19, TimeFrameType.Weekly)] [InlineData(19, TimeFrameType.Monthly)]
    [InlineData(20, TimeFrameType.Weekly)] [InlineData(20, TimeFrameType.Monthly)]
    [InlineData(21, TimeFrameType.Weekly)] [InlineData(21, TimeFrameType.Monthly)]
    [InlineData(22, TimeFrameType.Weekly)] [InlineData(22, TimeFrameType.Monthly)]
    public async Task Restarted_writer_accepts_historical_default_suffix_without_rewriting_audit(int fields, TimeFrameType period)
    {
        var command = Command(period);
        var bytes = Prefix(command, fields);
        var hash = SHA256.HashData(bytes);
        var payload = new CommandAuditPayload(CommandAuditPayloadFormat.MessagePack, CommandAuditMessagePackCodec.CurrentVersion, bytes, hash);
        await using (var writer = new PostgresCommandAuditWriter(fixture.Connection, new()))
            Assert.True((await writer.ReserveAsync(new(command.CommandId, command.StreamId, command.RouteTo.ToString(), command.CommandName,
                new DateTime(2026, 11, 24, 13, 6, 36, DateTimeKind.Utc), payload))).Accepted);

        await using var restarted = new PostgresCommandAuditWriter(fixture.Connection, new());
        for (var retry = 0; retry < 2; retry++)
        {
            var duplicate = await restarted.ReserveAsync(CommandAuditPreparation.Create(command, Codec));
            Assert.False(duplicate.Accepted);
            Assert.False(duplicate.PayloadConflict);
            Assert.False(duplicate.LegacyConflict);
        }
        foreach (var changed in new[] {
            command with { FuturesPrice = command.FuturesPrice + 0.25 },
            command with { VixFuturesPrice = command.VixFuturesPrice + 0.1 },
            command with { Timestamp = command.Timestamp.AddTicks(1) },
            command with { SourceCaptureRequired = true },
            command with { SourceEventId = Guid.NewGuid() },
            command with { InputUnavailableReason = "changed causal evidence" }
        })
            await Assert.ThrowsAsync<CommandAuditPayloadConflictException>(() => restarted.ReserveAsync(CommandAuditPreparation.Create(changed, Codec)).AsTask());

        await using var connection = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(fixture.Connection);
        await connection.OpenAsync();
        await using (var read = new NpgsqlCommand("SELECT commandpayload,commandpayloadsha256 FROM command_log WHERE commandid=$1", connection))
        {
            read.Parameters.AddWithValue(command.CommandId);
            await using var row = await read.ExecuteReaderAsync();
            Assert.True(await row.ReadAsync());
            Assert.Equal(bytes, row.GetFieldValue<byte[]>(0));
            Assert.Equal(hash, row.GetFieldValue<byte[]>(1));
        }
        // Integrity validation still applies after a compatible retry was recognized.
        await using (var corrupt = new NpgsqlCommand("UPDATE command_log SET commandpayloadsha256=$2 WHERE commandid=$1", connection))
        {
            corrupt.Parameters.AddWithValue(command.CommandId);
            corrupt.Parameters.AddWithValue(new byte[32]);
            await corrupt.ExecuteNonQueryAsync();
        }
        await Assert.ThrowsAsync<CommandAuditPayloadConflictException>(() => restarted.ReserveAsync(CommandAuditPreparation.Create(command, Codec)).AsTask());
    }

    [Fact]
    public void Compatibility_rejects_unknown_truncations_and_unknown_appended_fields()
    {
        var command = Command(TimeFrameType.Weekly);
        var unsupported = Prefix(command, 18);
        var restored = (GenerateFuturesItiSignalCommand)Codec.Deserialize(typeof(GenerateFuturesItiSignalCommand), unsupported, 1, 1);
        Assert.False(Codec.MatchesStoredEncoding(restored, unsupported));
        var bytes = Codec.Serialize(command).Bytes;
        var reader = new MessagePackReader(bytes);
        var count = reader.ReadArrayHeader();
        var buffer = new ArrayBufferWriter<byte>(); var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(count + 1);
        for (var i = 0; i < count; i++) foreach (var segment in reader.ReadRaw()) writer.WriteRaw(segment.Span);
        writer.Write("unknown future evidence"); writer.Flush();
        var future = buffer.WrittenMemory.ToArray();
        var decoded = (GenerateFuturesItiSignalCommand)Codec.Deserialize(typeof(GenerateFuturesItiSignalCommand), future, 1, 1);
        Assert.False(Codec.MatchesStoredEncoding(decoded, future));
    }

    [Fact]
    public async Task Binary_suffix_compatibility_does_not_accept_unverified_legacy_json()
    {
        var command = Command(TimeFrameType.Monthly);
        await using var connection = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(fixture.Connection);
        await connection.OpenAsync();
        await using var insert = new NpgsqlCommand("INSERT INTO command_log(commandid,streamid,actorname,commandname,commandtimestamp,commandstatus,commanddata) VALUES($1,$2,'FuturesItiSignalCommand',$3,'2026-11-24T13:06:36Z','InProgress','{}')", connection);
        insert.Parameters.AddWithValue(command.CommandId); insert.Parameters.AddWithValue(command.StreamId); insert.Parameters.AddWithValue(command.CommandName);
        await insert.ExecuteNonQueryAsync();
        await using var writer = new PostgresCommandAuditWriter(fixture.Connection, new());
        await Assert.ThrowsAsync<CommandAuditPayloadConflictException>(() => writer.ReserveAsync(CommandAuditPreparation.Create(command, Codec)).AsTask());
    }

    static GenerateFuturesItiSignalCommand Command(TimeFrameType period)
    {
        var date = new DateOnly(2026, 11, 24);
        var bucket = period == TimeFrameType.Weekly ? new DateOnly(2026, 11, 23) : new DateOnly(2026, 11, 1);
        var command = new GenerateFuturesItiSignalCommand("ES20261218", date, period,
            new DateTime(2026, 11, 24, 13, 6, 36, DateTimeKind.Utc).AddTicks(1691083), 7185.5, 25.1, bucket);
        return command with { CommandId = Guid.NewGuid(), Subject = new(ActorType.Command, GenerateFuturesItiSignalCommand.Actor,
            GenerateFuturesItiSignalCommand.Verb, command.EntityId.Format()) };
    }

    static byte[] Prefix(GenerateFuturesItiSignalCommand command, int fields)
    {
        var reader = new MessagePackReader(Codec.Serialize(command).Bytes); reader.ReadArrayHeader();
        var buffer = new ArrayBufferWriter<byte>(); var writer = new MessagePackWriter(buffer); writer.WriteArrayHeader(fields);
        for (var i = 0; i < fields; i++) foreach (var segment in reader.ReadRaw()) writer.WriteRaw(segment.Span);
        writer.Flush(); return buffer.WrittenMemory.ToArray();
    }
}
