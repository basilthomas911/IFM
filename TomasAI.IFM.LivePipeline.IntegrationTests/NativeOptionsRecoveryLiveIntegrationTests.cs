using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using NATS.Client.Core;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Recovery;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using Xunit;
using Xunit.Abstractions;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class DevelopmentOptionsRecoveryFactAttribute : FactAttribute
{
    public DevelopmentOptionsRecoveryFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("IFM_LIVE_OPTIONS_RECOVERY") != "1")
            Skip = "Opt-in Development fault injection: scripts/Verification/Test-ControlledOptionsRecovery.ps1 -LiveDevelopment";
    }
}

[CollectionDefinition("Live options recovery", DisableParallelization = true)]
public sealed class LiveOptionsRecoveryCollection;

[Collection("Live options recovery")]
public sealed class NativeOptionsRecoveryLiveIntegrationTests(ITestOutputHelper output)
{
    const string RequestedReason = "Requested native dataset recovery";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [DevelopmentOptionsRecoveryFact]
    [Trait("Category", "LiveDevelopment")]
    public async Task Controlled_options_recovery_clears_health_error_preserves_history_and_keeps_futures_monitoring()
    {
        // A fixed lease prevents simultaneous invocations of this fault-injection test.
        using var lease = new FileStream(Path.Combine(Path.GetTempPath(), "ifm-development-options-recovery.integration.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var api = Loopback(Environment.GetEnvironmentVariable("IFM_LIVE_OPTIONS_RECOVERY_API") ?? "http://localhost:22543", "http");
        var broker = Loopback(Environment.GetEnvironmentVariable("IFM_LIVE_OPTIONS_RECOVERY_NATS") ?? "nats://127.0.0.1:4222", "nats");
        var operation = Guid.NewGuid();
        var directory = Path.Combine(Environment.GetEnvironmentVariable("IFM_LIVE_OPTIONS_RECOVERY_RESULTS")
            ?? Path.Combine(Path.GetTempPath(), "ifm-options-recovery-results"), operation.ToString("N"));
        Directory.CreateDirectory(directory);
        output.WriteLine("Evidence: " + directory);
        void Save(string name, object value) => File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(value, Json));

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var token = timeout.Token;
        using var http = new HttpClient { BaseAddress = api, Timeout = TimeSpan.FromSeconds(10) };
        await using var connections = new NatsConnectionManager();
        await using var connection = new MarketDataHostConnection(connections, broker.AbsoluteUri, "development");
        async Task<T> Call<T>(string name, params object[] values)
        {
            var method = typeof(IMarketDataApi).GetMethods().Single(x => x.Name == name);
            var arguments = values.Select(MarketDataHostConnection.Encode).Append(Array.Empty<byte>()).ToArray();
            return await connection.PostAsync<T>("api/" + name,
                new MarketDataApiCall(MarketDataApiClient.Signature(method), arguments), token);
        }
        async Task<RecoveryRecord[]> History(DateOnly date, Guid? incident = null, int limit = 4096) =>
            await http.GetFromJsonAsync<RecoveryRecord[]>(
                $"/api/market-data/recovery-log?valueDate={date:yyyy-MM-dd}&dataset=GLBX.MDP3&limit={limit}"
                + (incident is { } id ? $"&operationId={id:D}" : ""), Json, token) ?? [];

        var before = await Call<MarketDataBackendStatus>(nameof(IMarketDataApi.GetBackendStatusAsync));
        Save("backend-before.json", before);
        Assert.True(before.Ready);
        Assert.Equal(MarketDataRecoveryOwnership.TokioDatasetOwner, before.RecoveryOwnership);
        var date = Assert.IsType<DateOnly>(before.ValueDate);
        var old = Assert.Single(before.Datasets, x => x.Role == "Options");
        AssertHealthy(old);
        var futures = before.Datasets.Where(x => x.Role == "Futures").ToArray();
        Assert.Equal(new[] { "GLBX.MDP3", "XCBF.PITCH" }, futures.Select(x => x.Dataset).Order().ToArray());
        foreach (var future in futures) AssertHealthy(future);
        // A bounded sample of existing history is re-read by operation below, so
        // a full day's log cannot hide the new incident or evict our comparison.
        var prior = await History(date, limit: 16);
        Save("history-before.json", prior);

        var captured = new ConcurrentDictionary<Guid, RecoveryRecord>();
        using var observing = CancellationTokenSource.CreateLinkedTokenSource(token);
        var client = await connection.GetClientAsync(token);
        await using var subscription = await client.Connection.SubscribeCoreAsync<RecordMarketDataFeedRecoveryCommand>(
            "Function.MarketDataFeedRecoveryRecordFunction.Record.*",
            serializer: NatsMessagePackSerializer<RecordMarketDataFeedRecoveryCommand>.Default,
            cancellationToken: observing.Token);
        // Passive subscriber only: never replies to or acknowledges the audit's
        // requests. The production recorder remains responsible for persistence.
        var reader = ObserveAuditAsync();
        async Task ObserveAuditAsync()
        {
            await foreach (var message in subscription.Msgs.ReadAllAsync(observing.Token))
            {
                var request = Assert.IsType<RecordMarketDataFeedRecoveryCommand>(message.Data);
                var fact = RecoveryRecord.Parse(request.Payload, request.Digest);
                Assert.True(captured.Count < 4096, "Unexpected audit volume during bounded verification.");
                if (captured.TryGetValue(fact.RecordId, out var previous)) AssertRecordEqual(previous, fact);
                else captured.TryAdd(fact.RecordId, fact);
            }
        }
        await client.Connection.PingAsync(token); // SUB is installed before fault acceptance.
        var injectedAt = DateTimeOffset.UtcNow;
        var watch = Stopwatch.StartNew();
        var observedRecovering = false;
        var observedRequestedErrorInHealth = false;
        TimeSpan? recoveredAt = null;
        Guid? incident = null;
        RecoveryRecord[] persisted = [];
        RecoveryRecord[] delivered = [];
        var samples = 0;
        var lastHistoryRead = TimeSpan.MinValue;
        var current = before;
        try
        {
            Save("request.json", new { operation, injectedAt, old.WorkerInstanceId, old.GenerationId, ValueDate = date });
            Assert.True(await Call<bool>(nameof(IMarketDataApi.InjectDevelopmentOptionWorkerFaultAsync),
                new MarketDataDevelopmentFaultRequest(operation, old.WorkerInstanceId, old.GenerationId, date)));
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (reader.IsCompleted) { await reader; throw new InvalidOperationException("Audit observation ended before verification."); }
                current = await Call<MarketDataBackendStatus>(nameof(IMarketDataApi.GetBackendStatusAsync));
                var next = Assert.Single(current.Datasets, x => x.Role == "Options");
                Assert.Equal(before.HostInstanceId, current.HostInstanceId);
                Assert.Equal(old.ProcessId, next.ProcessId);
                AssertFutures(futures, current);
                if (next.Healthy) Assert.Null(next.Error);
                if (!next.Healthy && next.Lifecycle == "Recovering")
                {
                    Assert.False(string.IsNullOrWhiteSpace(next.Error));
                    observedRequestedErrorInHealth |= next.Error == RequestedReason;
                }
                if (next.Healthy && next.Lifecycle == "Healthy" && next.WorkerInstanceId != old.WorkerInstanceId && next.GenerationId != old.GenerationId)
                    recoveredAt ??= watch.Elapsed;
                var sample = new { AtUtc = DateTimeOffset.UtcNow, ElapsedMilliseconds = watch.ElapsedMilliseconds,
                    current.HostInstanceId, Datasets = current.Datasets.Select(x => new { x.Role, x.Dataset, x.Running, x.Healthy, x.Lifecycle, x.Error, x.ProcessId, x.WorkerInstanceId, x.GenerationId }) };
                await File.AppendAllTextAsync(Path.Combine(directory, "observations.jsonl"),
                    JsonSerializer.Serialize(sample) + Environment.NewLine, token);
                samples++;

                var candidates = captured.Values.Where(x => x.Role == "Options" && x.Dataset == old.Dataset && x.ValueDate == date
                    && x.Kind == "Started" && x.LatestError == RequestedReason && x.OccurredAtUtc >= injectedAt.AddSeconds(-1)).ToArray();
                Assert.True(candidates.Length <= 1, "Another controlled recovery raced this test; audit correlation is ambiguous.");
                if (candidates.Length == 1) incident ??= candidates[0].OperationId;
                // An idle dataset can recover before the first HTTP/NATS health
                // read. The pre-installed audit subscription retains the exact
                // requested error even then. A later coverage change must not
                // masquerade as our controlled recovery.
                if (candidates.Length == 1)
                {
                    Assert.Equal(RequestedReason, candidates[0].OriginalError);
                    Assert.False(candidates[0].MonitoringReady);
                    observedRecovering = true;
                }
                if (incident is { } id && (lastHistoryRead == TimeSpan.MinValue || watch.Elapsed - lastHistoryRead >= TimeSpan.FromSeconds(1)))
                {
                    persisted = await History(date, id);
                    Save("recovery-episode.json", persisted);
                    lastHistoryRead = watch.Elapsed;
                }
                var observedEpisode = captured.Values.Where(x => x.OperationId == incident).ToArray();
                if (next.Healthy && next.Lifecycle == "Healthy" && observedRecovering && recoveredAt is { } recovered
                    && watch.Elapsed - recovered >= TimeSpan.FromSeconds(30)
                    && new[] { "Started", "ConnectionRestored", "Completed" }.All(kind => persisted.Any(x => x.Kind == kind))
                    && observedEpisode.All(fact => persisted.Any(x => x.RecordId == fact.RecordId)))
                {
                    delivered = observedEpisode;
                    break;
                }
                await Task.Delay(100, token);
            }
            Assert.True(observedRecovering, "Never observed the correlated native recovery start and requested error.");
            var started = Assert.Single(persisted, x => x.Kind == "Started");
            Assert.Equal(RequestedReason, started.LatestError);
            Assert.False(string.IsNullOrWhiteSpace(started.OriginalError));
            Assert.All(persisted, fact => Assert.Equal(started.OriginalError, fact.OriginalError));
            Assert.DoesNotContain(persisted, x => x.Kind is "Failed" or "Interrupted");
            Assert.Equal(persisted.Select(x => x.Sequence).Order(), persisted.Select(x => x.Sequence));
            foreach (var fact in delivered) AssertRecordEqual(fact, Assert.Single(persisted, x => x.RecordId == fact.RecordId));
            foreach (var group in prior.GroupBy(x => x.OperationId))
            {
                var retained = await History(date, group.Key);
                foreach (var fact in group) AssertRecordEqual(fact, Assert.Single(retained, x => x.RecordId == fact.RecordId));
            }
            // Re-read persisted history after the post-recovery observation; a
            // transient notification or an outbox file is not durable history.
            var reread = await History(date, incident);
            foreach (var fact in persisted) AssertRecordEqual(fact, Assert.Single(reread, x => x.RecordId == fact.RecordId));
            Save("history-retained.json", reread);
            current = await Call<MarketDataBackendStatus>(nameof(IMarketDataApi.GetBackendStatusAsync));
            AssertFutures(futures, current);
            AssertHealthy(Assert.Single(current.Datasets, x => x.Role == "Options"));
            var traffic = futures.Select(first =>
            {
                var last = current.Datasets.Single(x => x.Role == "Futures" && x.Dataset == first.Dataset);
                var count = Counter(last, "Provider events processed") - Counter(first, "Provider events processed");
                Assert.True(count > 0, $"No futures provider progress for {first.Dataset}; run during an active session.");
                return new { first.Dataset, first.GenerationId, ProviderEventsProcessed = count };
            }).ToArray();
            using var health = await http.GetFromJsonAsync<JsonDocument>("/health/ready", token);
            Assert.Equal("Healthy", health!.RootElement.GetProperty("status").GetString());
            foreach (var row in health.RootElement.GetProperty("entries").GetProperty("market_data_runtime").GetProperty("data").GetProperty("datasets").EnumerateArray())
            {
                Assert.True(row.GetProperty("healthy").GetBoolean());
                Assert.Equal(JsonValueKind.Null, row.GetProperty("error").ValueKind);
            }
            Save("health-after.json", health.RootElement);
            Save("backend-after.json", current);
            Save("verification-summary.json", new { Passed = true, RequestOperation = operation, AuditOperation = incident,
                RecoverySeconds = recoveredAt!.Value.TotalSeconds, ObservationSeconds = watch.Elapsed.TotalSeconds, Samples = samples,
                ObservedRecoveringWithError = observedRecovering, HealthyError = (string?)null, HistoryKinds = persisted.Select(x => x.Kind),
                ObservedRequestedErrorInHealth = observedRequestedErrorInHealth, RecoveryErrorEvidence = "Correlated native Started audit and persisted history",
                PriorHistoryRecordsPreserved = prior.Length, SameHostProcess = true, FuturesUnchangedAndHealthy = true, FuturesTraffic = traffic });
            output.WriteLine($"PASS: error cleared after {recoveredAt.Value.TotalSeconds:F2}s; audit={incident}; {samples} futures samples; prior facts retained={prior.Length}.");
        }
        finally
        {
            Save("audit-observed.json", captured.Values.OrderBy(x => x.OperationId).ThenBy(x => x.Sequence).ToArray());
            observing.Cancel();
            try { await reader; } catch (OperationCanceledException) when (observing.IsCancellationRequested) { }
        }
    }

    static Uri Loopback(string address, string scheme)
    {
        var uri = new Uri(address);
        Assert.True(uri.IsLoopback && uri.Scheme == scheme && string.IsNullOrEmpty(uri.UserInfo), "Live recovery test requires loopback Development endpoints.");
        return uri;
    }

    static void AssertHealthy(MarketDataDatasetStatus row)
    {
        Assert.True(row.Running); Assert.True(row.Healthy); Assert.Equal("Healthy", row.Lifecycle); Assert.Null(row.Error);
    }

    static long Counter(MarketDataDatasetStatus row, string name)
    {
        Assert.NotNull(row.Counters);
        Assert.True(row.Counters.TryGetValue(name, out var value), $"Missing {row.Role}/{row.Dataset} counter: {name}");
        return value;
    }

    static void AssertFutures(MarketDataDatasetStatus[] baseline, MarketDataBackendStatus current)
    {
        foreach (var first in baseline)
        {
            var row = Assert.Single(current.Datasets, x => x.Role == "Futures" && x.Dataset == first.Dataset);
            AssertHealthy(row);
            Assert.Equal(first.WorkerInstanceId, row.WorkerInstanceId); Assert.Equal(first.GenerationId, row.GenerationId); Assert.Equal(first.ProcessId, row.ProcessId);
            foreach (var counter in new[] { "Provider error events", "Processing failures", "Provider session attempts", "Recovery episodes" })
                Assert.Equal(Counter(first, counter), Counter(row, counter));
        }
    }

    static void AssertRecordEqual(RecoveryRecord expected, RecoveryRecord actual) =>
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
}
