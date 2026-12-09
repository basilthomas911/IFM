using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayRequiredProjectionOriginalArchiveTests
{
    sealed class OriginalArchiveFactAttribute : FactAttribute
    {
        public OriginalArchiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_REQUIRED_PROJECTION_ORIGINAL_SOURCES") is not { Length: > 0 })
                Skip = "Requires the explicitly retained failed-e76 original encoded source archive; no database is contacted.";
        }
    }

    [OriginalArchiveFact, Trait("Category", "OriginalArchiveReadOnly")]
    public async Task AllOriginal6074EnvelopesUseOwningReaderAndRetainActualUnresolvedDispositions()
    {
        var sourcePath = Environment.GetEnvironmentVariable("IFM_REQUIRED_PROJECTION_ORIGINAL_SOURCES")!;
        var statePath = Environment.GetEnvironmentVariable("IFM_REQUIRED_PROJECTION_ORIGINAL_STATES")!;
        Assert.Equal("9af25043090de845593562d71a30a1bc2e9689851970bb16668513c2ac461d8f", Hash(sourcePath));
        var stateHash = Hash(statePath);
        using var original = JsonDocument.Parse(await File.ReadAllBytesAsync(statePath));
        var root = original.RootElement;
        Assert.Equal("e76fd196-1c5b-563a-9c13-8c9d0b549743", root.GetProperty("RunId").GetString());
        Assert.Equal("Failed", root.GetProperty("OriginalWorkerOutcome").GetString());
        var rows = root.GetProperty("Rows").EnumerateArray().ToArray();
        var fence = rows.Where(row => row.GetProperty("Kind").GetString() == "OriginalSourceReference")
            .Max(row => row.GetProperty("EventId").GetInt64());
        var states = rows.Where(row => row.GetProperty("Kind").GetString() == "ExactCurrentProjectorDisposition")
            .Select(row => row.GetProperty("State")).GroupBy(row => row.GetProperty("eventid").GetInt64())
            .ToDictionary(group => group.Key, group => group.ToArray());
        Assert.DoesNotContain(rows, row => row.GetProperty("Kind").GetString() == "UnpublishedOriginalOutbox");

        // The original v39 audit omitted its effective runtime plan. This inventory is
        // reconstructed ONLY from actual decoded instance requirements, and is deliberately
        // marked unavailable for historical routing qualification. It cannot pass the run.
        var contracts = new Dictionary<(Type, string, string), SupervisorProjectionContract>();
        var decoded = 0;
        foreach (var line in File.ReadLines(sourcePath))
        {
            using var document = JsonDocument.Parse(line);
            var source = Source(document.RootElement);
            var instance = source.ToDomainEvent();
            Assert.IsNotType<UnknownEvent>(instance);
            Assert.Equal(source.EventVersion, instance.EventId);
            Assert.Equal(source.CommandId, instance.CommandId);
            Assert.Equal(source.Origin, MessageOrigins.Get(instance));
            if (instance is IRequireDurableProjection { RequiresDurableProjection: true } required)
            {
                var rule = required.RequiredProjection;
                contracts.TryAdd((instance.GetType(), rule.ActorName, rule.ProjectorName),
                    new(rule.ActorName, rule.ProjectorName, instance.GetType(), true, EventProjectionIdempotencyStrategy.NaturalKeyMutation, true));
            }
            decoded++;
        }
        Assert.Equal(6074, decoded);
        var plan = new SupervisorProjectionContractPlan([.. contracts.Values], ["OriginalV39EffectivePlanNotRetained_DeclaredInstanceInventoryOnly"]);
        using var stream = new StreamReader(sourcePath);
        long last = 0;
        IReadOnlyList<RequiredProjectionAuditRow> Page(long after, long through, int limit)
        {
            Assert.Equal(last, after);
            Assert.True(through == long.MaxValue || through == fence);
            var result = new List<RequiredProjectionAuditRow>();
            for (var count = 0; count < limit && stream.ReadLine() is { } line; count++)
            {
                using var document = JsonDocument.Parse(line);
                var source = Source(document.RootElement);
                Assert.True(source.EventVersion > last); last = source.EventVersion;
                if (!states.TryGetValue(source.EventVersion, out var owners))
                    result.Add(new(source, fence, null, null, null, null, null, null, null, null, null, null, 0));
                else foreach (var owner in owners)
                {
                    string? Text(string key) => owner.GetProperty(key).ValueKind == JsonValueKind.Null ? null : owner.GetProperty(key).GetString();
                    long? Number(string key) => owner.GetProperty(key).ValueKind == JsonValueKind.Null ? null : owner.GetProperty(key).GetInt64();
                    result.Add(new(source, fence, Text("actorname"), Text("projectorname"), Text("outcome"), Text("stage"),
                        Number("eventstreamid"), Number("streamversion"), Text("sourceeventname"), Number("revision"),
                        Text("blockedreason"), Text("errormessage"), 0));
                }
            }
            return result;
        }
        var db = Substitute.For<IEventSourceActorDbReadContext>();
        db.ReadRequiredProjectionAuditPageAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(Page(call.ArgAt<long>(0), call.ArgAt<long>(1), call.ArgAt<int>(2))));
        var result = await new ReplayRequiredProjectionReconciliation(db, () => plan).CaptureAsync(default);
        Assert.False(result.Summary.Reconciled);
        Assert.Equal(6074, result.Summary.SourcesInspected);
        Assert.Equal(0, result.Summary.UndecodableSources);
        Assert.Empty(result.DecodeIssues!);
        Assert.Equal(793, result.Summary.UnresolvedDispositions);
        Assert.Equal(784, result.Dispositions.Count(row => row.ProjectorName == "BrokerAccountEventProjector" && row.Problems.Contains("UnresolvedDisposition", StringComparer.Ordinal)));
        Assert.Equal(9, result.Dispositions.Count(row => row.ProjectorName == "StrategyExecutionHandoffEventProjector" && row.Problems.Contains("UnresolvedDisposition", StringComparer.Ordinal)));
        Assert.Equal(stateHash, Hash(statePath));
        Assert.Equal("9af25043090de845593562d71a30a1bc2e9689851970bb16668513c2ac461d8f", Hash(sourcePath));
        if (Environment.GetEnvironmentVariable("IFM_REQUIRED_PROJECTION_ORIGINAL_AUDIT_OUTPUT") is { Length: > 0 } output)
        {
            await using var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(destination, new { Scope = "OfflineOriginalFailedE76Revalidation_NotOriginalPass",
                SourceEnvelopeSha256 = Hash(sourcePath), StateArtifactSha256 = stateHash, DecodedSources = decoded,
                HistoricalEffectivePlanCaptured = false, PlanBasis = "ReconstructedDeclaredInstanceRequirementsOnly",
                OriginalOutcomeUnchanged = "Failed", NoDatabaseOrActorCalls = true, Evidence = result });
        }
    }
    static EventLogReadModel Source(JsonElement row)
    {
        var payload = Convert.FromBase64String(row.GetProperty("PayloadBase64").GetString()!);
        Assert.Equal(row.GetProperty("PayloadSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(payload)));
        return new(row.GetProperty("EventStreamId").GetInt64(), row.GetProperty("EventName").GetString()!,
            row.GetProperty("EventTypeName").GetString()!, row.GetProperty("EventId").GetInt64(), payload,
            row.GetProperty("CommandId").GetGuid(), row.GetProperty("EventTimestamp").GetString()!,
            row.GetProperty("StreamVersion").GetInt64(), MessageOriginJson.Deserialize(row.GetProperty("OriginJson").GetString()));
    }
    static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }
}
