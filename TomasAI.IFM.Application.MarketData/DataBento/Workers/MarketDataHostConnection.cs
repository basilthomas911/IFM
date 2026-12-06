using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Diagnostics;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using MessagePack;
using MessagePack.Resolvers;
using NATS.Client.Core;
using NATS.Net;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
namespace TomasAI.IFM.Application.MarketData.Databento.Workers;

[MessagePackObject]
public sealed record MarketDataHostRequest([property: Key(0)] string Path, [property: Key(1)] byte[] Payload,
    [property: Key(2)] Guid OperationId, [property: Key(3)] DateTime DeadlineUtc);
[MessagePackObject]
public sealed record MarketDataHostReply([property: Key(0)] byte[] Payload, [property: Key(1)] string? Error);

/// <summary>Versioned NATS request/reply and binary event transport for one deployment scope.</summary>
public sealed class MarketDataHostConnection : IAsyncDisposable
{
    readonly NatsConnectionManager connections;
    readonly TimeProvider clock;
    readonly TimeProvider physicalClock;
    readonly string url;
    readonly TomasAI.IFM.Shared.EventModelActor.Contracts.IRealtimeSessionRecorder? recorder;
    public string Scope { get; }
    public static MessagePackSerializerOptions Serialization { get; } = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance).WithSecurity(MessagePackSecurity.UntrustedData);
    public MarketDataHostConnection(NatsConnectionManager connections, string url, string scope,
        TimeProvider? timeProvider = null, TomasAI.IFM.Shared.Time.PhysicalTime? physicalTime = null,
        TomasAI.IFM.Shared.EventModelActor.Contracts.IRealtimeSessionRecorder? sessionRecorder = null)
    {
        if (string.IsNullOrWhiteSpace(scope) || scope.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("A single deployment scope token is required.", nameof(scope));
        this.connections = connections;
        clock = timeProvider ?? TimeProvider.System;
        physicalClock = physicalTime?.Provider ?? TimeProvider.System;
        this.url = url;
        recorder = sessionRecorder;
        Scope = $"ifm.{scope}.marketdata.v1";
    }
    public ValueTask<NatsClient> GetClientAsync(CancellationToken token) => connections.GetClientAsync(url, token);
    /// <summary>One owned data-plane connection: bounded publication backpressure cannot block control replies.</summary>
    internal async ValueTask<NatsClient> OpenPublicationClientAsync(CancellationToken token)
    {
        var client = new NatsClient(new NatsOpts { Url = url, Name = "TomasAI.IFM.MarketData.Publications",
            DrainSubscriptionsOnDispose = false });
        try { await client.ConnectAsync().AsTask().WaitAsync(token).ConfigureAwait(false); return client; }
        catch { await client.DisposeAsync().ConfigureAwait(false); throw; }
    }
    public string ControlSubject(string path) => path is "ready" or "api/GetBackendStatusAsync" or "api/GetBackendReadSnapshotAsync"
        ? Scope + ".observe" : Scope + (path.EndsWith("/stop", StringComparison.Ordinal)
        || path is "api/RecoverMarketDataAsync" or "api/StopAsync" ? ".stop" : ".control");
    public string Publications(string role, Guid worker) => $"{Scope}.publications.{role}.{worker:N}";
    public static byte[] Encode<T>(T value) => MessagePackSerializer.Serialize(value, Serialization);
    public static T Decode<T>(byte[] value) => MessagePackSerializer.Deserialize<T>(value, Serialization);
    /// <summary>Recovery owns its deadline in Host; RPC must not introduce a competing timer.</summary>
    public static bool IsRecoveryRequest(string path) => path is "api/RecoverMarketDataAsync" or "api/RepairOptionObservationsAsync"
        or "api/ReconcileCommittedSubscriptionsAsync"
        || path.EndsWith("/reset", StringComparison.Ordinal);
    public Task<T> PostAsync<T>(string path, object request, CancellationToken token, Guid? operationId = null)
        => PostCoreAsync<T>(path, request, null, token, operationId);

    /// <summary>Sends an independently owned existing-protocol payload without serializing it again.</summary>
    internal Task<T> PostSerializedAsync<T>(string path, byte[] payload, CancellationToken token, Guid? operationId = null)
        => PostCoreAsync<T>(path, null, payload, token, operationId);

    async Task<T> PostCoreAsync<T>(string path, object? request, byte[]? payload, CancellationToken token, Guid? operationId)
    {
        var id = operationId ?? Guid.NewGuid();
        using var trace = path.Contains("Option", StringComparison.Ordinal) || path.Contains("TradeFeedRecovery", StringComparison.Ordinal)
            ? new OptionFeedTrace("option.host.rpc." + path, null, id.ToString(), realtime: true) : null;
        var recovery = IsRecoveryRequest(path);
        var budget = recovery ? Timeout.InfiniteTimeSpan : path == "api/RefreshInstrumentDefinitionsAsync" ? TimeSpan.FromMinutes(30)
            : path == "api/LoadHistoricalAsync" ? TimeSpan.FromMinutes(25)
            : path == "api/ReadEmaSeedBarsAsync" ? TimeSpan.FromMinutes(4)
            : path.EndsWith("/start", StringComparison.Ordinal) || path is "api/StartAsync" or "api/ReadFiveMinuteSeedBarsAsync" or "api/ReadIndicatorSeedBarsAsync" or "api/RefreshOptionCalendarAsync"
            ? TimeSpan.FromSeconds(180) : path is "api/AcquireOptionScopeAsync" or "api/PrepareCompositionAsync" ? TimeSpan.FromSeconds(90)
            : path is "api/ReadTradeFeedRecoveryAsync" or "api/LoadTradeFeedRecoveryAsync" or "api/EnableTradeFeedRecoveryAsync"
                or "api/DisableTradeFeedRecoveryAsync" or "api/CloseTradeFeedRecoveryAsync" ? TimeSpan.FromMinutes(2)
            : TimeSpan.FromSeconds(30);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (!recovery) deadline.CancelAfter(budget);
        var client = await GetClientAsync(deadline.Token).ConfigureAwait(false);
        var body = payload ?? MessagePackSerializer.Serialize(request!.GetType(), request, Serialization, deadline.Token);
        var envelope = new MarketDataHostRequest(path, body, id, recovery ? DateTime.MaxValue : physicalClock.GetUtcNow().UtcDateTime.Add(budget));
        // RPC identity belongs to this envelope, not a potentially shared value such as Array.Empty<T>().
        var origin = MessageOrigins.ForPublication(envelope, clock);
        MessageOrigins.Restore(envelope, origin);
        var startedAt = recorder is { Enabled: true } ? clock.GetUtcNow() : default;
        NatsMsg<MarketDataHostReply> reply;
        try
        {
            reply = await client.RequestAsync<MarketDataHostRequest, MarketDataHostReply>(ControlSubject(path),
                envelope,
                headers: global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Add(
                    global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Headers(), origin),
                requestSerializer: NatsMessagePackSerializer<MarketDataHostRequest>.Default,
                replySerializer: NatsMessagePackSerializer<MarketDataHostReply>.Default,
                replyOpts: new NatsSubOpts { Timeout = budget }, cancellationToken: deadline.Token).ConfigureAwait(false);
            if (reply.Data is null) throw new InvalidDataException("MarketData Host returned no result.");
        }
        catch (Exception transportError) when (recorder is { Enabled: true })
        {
            // A missing original response is evidence too. The replay refuses this explicit
            // unsupported transport outcome rather than fabricating a successful provider reply.
            using var captureFailure = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await RecordExchangeAsync(new(envelope, new([], null), startedAt, clock.GetUtcNow(), null,
                MessageOriginBinary.Serialize(origin), transportError is OperationCanceledException
                    ? token.IsCancellationRequested ? "CallerCancelled" : "PhysicalDeadlineExpired" : transportError.GetType().Name),
                origin, captureFailure.Token).ConfigureAwait(false);
            throw;
        }
        if (recorder is { Enabled: true })
        {
            var capturedReplyOrigin = global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Read(reply.Headers);
            await RecordExchangeAsync(new(envelope, reply.Data!, startedAt, clock.GetUtcNow(),
                capturedReplyOrigin is null ? null : MessageOriginBinary.Serialize(capturedReplyOrigin), MessageOriginBinary.Serialize(origin)),
                origin, deadline.Token).ConfigureAwait(false);
        }
        if (reply.Data.Error is { } error) throw new InvalidOperationException(error);
        var result = Decode<T>(reply.Data.Payload);
        var replyOrigin = global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Read(reply.Headers);
        // Decoded values can be shared singletons. Their source provenance, when present, is carried
        // by explicit payload sidecars; the reply creation time belongs only to the RPC envelope.
        MessageOrigins.Restore(reply.Data, replyOrigin);
        trace?.Complete();
        return result;
    }
    async Task RecordExchangeAsync(Remote.RecordedMarketDataExchange exchange, MessageOrigin origin, CancellationToken token)
    {
        var originalWire = Encode(exchange);
        var receipt = await recorder!.RecordAsync(new()
        {
            Kind = "BackendRpc", LogicalSourceKey = Guid.NewGuid().ToString("N"), Subject = ControlSubject(exchange.Request.Path),
            OriginalWire = originalWire, Origin = origin
        }, token).ConfigureAwait(false);
        if (!string.Equals(receipt.OriginalWireSha256, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(originalWire)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Session archive did not prove the original backend exchange.");
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
