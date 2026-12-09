using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Original captured genuine receipt bytes, not a historical trade
/// qualification. No services, database or actor runtime is started.</summary>
public sealed class EsDailyGenuineCapturedReceiptTests
{
    [Fact]
    public async Task OriginalGenuineWalEventAndAuditBytesResolveOfflineAfterTheRunDatabaseIsRetired()
    {
        using var fixture = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,
            "genuine-es-20261104-indicator-receipts-v1.json")));
        var data = fixture.RootElement;
        Assert.Equal("GenuineCapturedIndicatorReceipts.NotATradeBacktest", data.GetProperty("Kind").GetString());
        var wal = Convert.FromBase64String(data.GetProperty("OriginalFirstWalRecordBase64").GetString()!);
        Assert.Equal(data.GetProperty("OriginalFirstWalRecordSha256").GetString(), Sha(wal));
        var original = EsDailyPreservedRunReceiptTests.Decode(wal);
        var source = DispatchProxy.Create<IEventSourceActorDbContext, EsDailyIndicatorReceiptReaderTests.ReceiptProxy>();
        var proxy = (EsDailyIndicatorReceiptReaderTests.ReceiptProxy)(object)source;
        foreach (var row in data.GetProperty("Events").EnumerateArray())
        {
            var bytes = Convert.FromBase64String(row.GetProperty("EventPayloadBase64").GetString()!);
            Assert.Equal(row.GetProperty("EventPayloadSha256").GetString(), Sha(bytes));
            var fact = new EventStreamReadModel { EventVersion = row.GetProperty("EventVersion").GetInt64(),
                StreamVersion = row.GetProperty("StreamVersion").GetInt64(), EventTypeName = row.GetProperty("EventTypeName").GetString()!,
                EventData = bytes, Origin = Origin(row.GetProperty("MessageOriginJson")) };
            var head = row.GetProperty("StreamHead").GetInt64();
            proxy.Windows[row.GetProperty("EventStream").GetString()!] = new(head,
                [new(head, AggregateCheckpointRowKind.SourceEvent, fact.StreamVersion, fact)]);
        }
        var audit = data.GetProperty("Audit"); var payload = Convert.FromBase64String(audit.GetProperty("PayloadBase64").GetString()!);
        var expected = Convert.FromHexString(audit.GetProperty("Sha256").GetString()!);
        Assert.Equal(expected, SHA256.HashData(payload));
        var commandId = audit.GetProperty("CommandId").GetGuid();
        proxy.Audits[commandId] = new(commandId, audit.GetProperty("StreamId").GetString()!,
            Enum.Parse<BoundedContextName>(audit.GetProperty("ActorName").GetString()!), audit.GetProperty("CommandName").GetString()!,
            DateTime.Parse(audit.GetProperty("CommandTimestamp").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            audit.GetProperty("CommandData").GetString()!, payload, audit.GetProperty("Format").GetInt16(),
            audit.GetProperty("Version").GetInt32(), expected, Origin(audit.GetProperty("MessageOriginJson")));
        using var reader = new EsDailyIndicatorReceiptReader(source);
        var evidence = await reader.ReadAsync(original, default);
        Assert.Equal(851, evidence.EmaEventLogId); Assert.Equal(1758, evidence.AtrEventLogId);
        Assert.NotNull(reader.LastQualifiedLineage);
        var proof = data.GetProperty("ExpectedProof");
        Assert.Equal(proof.GetProperty("EmaObservationId").GetGuid(), reader.LastQualifiedLineage.EmaObservationId);
        Assert.Equal(proof.GetProperty("AtrObservationId").GetGuid(), reader.LastQualifiedLineage.AtrObservationId);
        Assert.Equal(proof.GetProperty("SourceBarSha256").GetString(), reader.LastQualifiedLineage.SourceBarSha256);
        // Preserve existing evidence keys and original audit/WAL encodings.
        Assert.Equal(Enumerable.Range(0, 10).Select(value => (int?)value), typeof(EsDailyIndicatorEvidence).GetProperties()
            .Select(property => property.GetCustomAttribute<KeyAttribute>()?.IntKey).Where(value => value is not null).Order());
        var codec = new CommandAuditMessagePackCodec();
        var originalAudit = (StartFuturesAtrSignalCommand)codec.Deserialize(typeof(StartFuturesAtrSignalCommand), payload, 1, 1);
        Assert.True(codec.MatchesStoredEncoding(originalAudit, payload));
        Assert.Equal(expected, SHA256.HashData(payload));
        Assert.Equal(data.GetProperty("OriginalFirstWalRecordSha256").GetString(), Sha(wal));
    }
    static MessageOrigin? Origin(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : MessageOriginJson.Deserialize(value.GetString());
    static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
