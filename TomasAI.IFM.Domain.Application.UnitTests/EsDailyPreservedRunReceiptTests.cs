using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyPreservedRunReceiptTests
{
    sealed class PreservedReceiptFactAttribute : FactAttribute
    { public PreservedReceiptFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_WAL") is not { Length: > 0 }) Skip = "Opt-in read-only preserved genuine run receipt verification."; } }

    [PreservedReceiptFact, Trait("Category", "SelfContained")]
    public async Task CaptureOriginalFrozenWalInputsWithoutAnyDatabaseOrActorCall()
    {
        var bytes = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_WAL")!);
        var original = Decode(bytes);
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_REPORT")!, JsonSerializer.Serialize(new
        { Kind = "GenuineOriginalWalInputDiagnosis.NotATradeBacktest", OriginalBytes = bytes.Length,
            OriginalSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)), original.CommandId, original.ContractId, original.ValueDate,
            original.Timestamp, original.FuturesPrice, original.InputsFrozen, original.DailyAtr, original.MorningObservation,
            original.EsDailyInputs, original.InputUnavailableReason, original.SourceCaptureRequired, original.SourceEventId, original.SourceCursor,
            NoDatabaseCalls = true, NoActorRequests = true, NoSourceWrites = true }, new JsonSerializerOptions { WriteIndented = true }));
    }

    [PreservedReceiptFact, Trait("Category", "SelfContained")]
    public async Task CaptureOriginalReadOnlyReceiptCandidatesAndAuditLineageForDiagnosis()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_CONNECTION"));
        Assert.Equal("127.0.0.1", connection.Host); Assert.Equal(15432, connection.Port); Assert.StartsWith("ifm_backtest_", connection.Database);
        connection.Options = "-c default_transaction_read_only=on";
        var bytes = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_WAL")!);
        var original = Decode(bytes); var observation = (original.EsDailyInputs?.Observation ?? original.MorningObservation)!;
        var frozenAtr = (original.EsDailyInputs?.Atr ?? original.DailyAtr)!;
        var settings = new DbConnectionSettings(); settings.Add(EventSourceActorDbContext.EventSourceActorDbConnection, connection.ConnectionString, "System.Data.Postgres");
        EventSourceActorDbContext? context = null; var factory = new DbContextFactory(new DbContextResolver(_ => context!));
        context = new(settings, factory, NullLogger<DbProvider>.Instance);
        var candidates = new List<object>(); var emaFacts = new List<FuturesEmaSignalGeneratedEvent>(); var atrFacts = new List<FuturesAtrSignalGeneratedEvent>();
        var owners = EsDailyIndicatorReceiptReader.EmaOwnerCandidates(original.ContractId).Select(owner =>
            new ActorSubject(ActorType.Command, GenerateFuturesEmaSignalCommand.Actor, GenerateFuturesEmaSignalCommand.Verb, owner.Format()).StreamId).ToList();
        var atrDate = original.EsDailyInputs?.AtrValueDate is { } date && date != default ? date : original.ValueDate;
        owners.Add(new ActorSubject(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb,
            new FuturesAtrSignalEntityId(original.ContractId, atrDate, TimeFrameType.FiveMinutes, 14).Format()).StreamId);
        foreach (var stream in owners)
        {
            var window = await context.ReadAggregateCheckpointWindowAsync(stream, stream + ".ReadOnlyDiagnosis", default, maximumCheckpointRevision: 0, replayAfter: 0);
            foreach (var row in window.Rows)
            {
                if (row.Event is not { } stored) continue;
                var fact = stored.ToDomainEvent();
                var include = fact is FuturesEmaSignalGeneratedEvent e && e.FuturesEmaSignal.Metadata.ObservationId.Value == observation.EmaObservationId
                    || fact is FuturesAtrSignalGeneratedEvent a && a.FuturesAtrSignal.Metadata is { } metadata
                    && metadata.MarketDataAsOfUtc.UtcDateTime == frozenAtr.ObservedAtUtc;
                if (!include) continue;
                if (fact is FuturesEmaSignalGeneratedEvent ema) emaFacts.Add(ema);
                if (fact is FuturesAtrSignalGeneratedEvent atr) atrFacts.Add(atr);
                candidates.Add(new { Stream = stream, window.Head, Stored = stored, Fact = fact });
            }
        }
        var audits = new List<object>(); var proof = new List<object>();
        foreach (var atr in atrFacts)
        {
            var audit = await context.GetCommandLogAsync(atr.CommandId); Assert.NotNull(audit); audits.Add(audit);
            var codec = new CommandAuditMessagePackCodec();
            var start = audit.CommandName == nameof(StartFuturesAtrSignalCommand)
                ? (StartFuturesAtrSignalCommand)codec.Deserialize(typeof(StartFuturesAtrSignalCommand), audit.CommandPayload!, 1, 1, audit.Origin) : null;
            var contractBar = start?.HistoricalSeed?.SingleOrDefault(bar => bar.ObservationId == atr.FuturesAtrSignal.Metadata!.ObservationId);
            foreach (var ema in emaFacts)
            {
                var lineage = await EsDailyIndicatorLineage.ReadAsync(context, ema, atr, default);
                var normalized = contractBar is null ? null : ema.Observation with { MarketSeriesIdentity = contractBar.MarketSeriesIdentity,
                    ObservationId = contractBar.ObservationId, CalculatedAtUtc = contractBar.CalculatedAtUtc, ValidationIssues = contractBar.ValidationIssues };
                var differences = contractBar is null ? [] : typeof(FuturesTradeSessionBarReadModel).GetProperties()
                    .Where(property => !Equals(property.GetValue(normalized), property.GetValue(contractBar)))
                    .Select(property => new { Name = property.Name, Ema = property.GetValue(normalized), Atr = property.GetValue(contractBar) }).ToArray();
                proof.Add(new { EmaEventId = ema.Id, AtrEventId = atr.Id, Lineage = lineage, ContractBar = contractBar,
                    EmaBar = ema.Observation, EmaSignal = ema.FuturesEmaSignal, AtrSignal = atr.FuturesAtrSignal, Differences = differences });
            }
        }
        string? readerError = null; using var reader = new EsDailyIndicatorReceiptReader(context);
        try { await reader.ReadAsync(original, default); } catch (InvalidOperationException error) { readerError = error.Message; }
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_REPORT")!, JsonSerializer.Serialize(new
        { Kind = "GenuineCapturedReadOnlyReceiptDiagnosis.NotATradeBacktest", OriginalWalBytes = bytes.Length,
            OriginalWalSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)), OriginalWalBase64 = Convert.ToBase64String(bytes),
            original.ContractId, original.ValueDate, Observation = observation, Atr = frozenAtr,
            Candidates = candidates, Audits = audits, Proof = proof, ReaderError = readerError, NoSourceHistoryWrites = true },
            new JsonSerializerOptions { WriteIndented = true }));
        Assert.NotEmpty(candidates);
    }

    [PreservedReceiptFact, Trait("Category", "SelfContained")]
    public async Task OriginalFrozenWalResolvesExactIndependentIndicatorReceiptsWithoutChangingAnyStoredSourceBytes()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_CONNECTION"));
        Assert.Equal("127.0.0.1", connection.Host); Assert.Equal(15432, connection.Port);
        Assert.StartsWith("ifm_backtest_", connection.Database);
        connection.Options = "-c default_transaction_read_only=on";
        var wal = Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_WAL")!;
        var before = await File.ReadAllBytesAsync(wal); var checksum = Convert.ToHexStringLower(SHA256.HashData(before));
        var original = Decode(before);
        var settings = new DbConnectionSettings(); settings.Add(EventSourceActorDbContext.EventSourceActorDbConnection, connection.ConnectionString, "System.Data.Postgres");
        EventSourceActorDbContext? context = null;
        var factory = new DbContextFactory(new DbContextResolver(_ => context!));
        context = new(settings, factory, NullLogger<DbProvider>.Instance);
        using var reader = new EsDailyIndicatorReceiptReader(context);
        var evidence = await reader.ReadAsync(original, default);
        Assert.True(evidence.EmaEventLogId > 0); Assert.True(evidence.AtrEventLogId > 0);
        Assert.NotNull(reader.LastQualifiedLineage);
        Assert.NotEqual(reader.LastQualifiedLineage.EmaObservationId, reader.LastQualifiedLineage.AtrObservationId);
        Assert.Equal(checksum, Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(wal))));
        var report = Environment.GetEnvironmentVariable("IFM_BACKTEST_RECEIPT_REPORT");
        if (!string.IsNullOrEmpty(report)) await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new
        { ReadOnly = true, OriginalWalSha256 = checksum, OriginalWalBytes = before.Length, Evidence = evidence,
            LineageProof = reader.LastQualifiedLineage, NoActorRequests = true, NoOrders = true, NoSourceHistoryWrites = true }));
    }
    internal static GenerateFuturesItiSignalCommand Decode(byte[] bytes)
    {
        var length = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        Assert.InRange(length, 1, 60 * 1024); var payload = bytes.AsSpan(36, length).ToArray();
        Assert.Equal(bytes.AsSpan(4, 32).ToArray(), SHA256.HashData(payload));
        var reader = new MessagePackReader(new ReadOnlySequence<byte>(payload));
        var fields = reader.ReadMapHeader(); byte[]? sources = null; string? origin = null, sha = null;
        for (var i = 0; i < fields; i++)
            switch (reader.ReadString())
            {
                case "source": sources = reader.ReadBytes()!.Value.ToArray(); break;
                case "origin": origin = reader.ReadString(); break;
                case "sha256": sha = reader.ReadString(); break;
                default: reader.Skip(); break;
            }
        Assert.NotNull(sources); Assert.NotNull(origin);
        Assert.Equal(sha, Convert.ToHexStringLower(SHA256.HashData(sources)));
        var batch = MessagePackSerializer.Deserialize<byte[][]>(sources);
        return FuturesItiJournalEnvelope.DecodeCapturedReplayInput(batch[0], 1, MessageOriginBinary.Deserialize(origin));
    }
}
