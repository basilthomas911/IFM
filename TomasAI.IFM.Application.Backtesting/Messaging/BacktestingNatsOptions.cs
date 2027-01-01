using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.Messaging;

/// <summary>Closed worker transport composition. Credentials stay inside the
/// worker-owned connection manager; all compatibility producers inherit the same
/// connection and logical clock without credentials in a URL or process globals.</summary>
public sealed class BacktestingNatsOptions : INatsProducerOptions, INatsConsumerOptions,
    INatsJetStreamProducerOptions, INatsJetStreamConsumerOptions, INatsRuntimeBinding
{
    public const string DedicatedUrl = "nats://127.0.0.1:14222";
    public const string IsolatedQualificationUrl = "nats://127.0.0.1:14223";
    readonly string dedicatedUrl;
    readonly NatsConnectionManager connection;
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalWorkRegistry? work;

    public BacktestingNatsOptions(ReplayGeneration generation, ReplayTimeProvider clock, NatsConnectionManager connection,
        ReplayCausalWorkRegistry? work = null)
        : this(generation, clock, connection, work, DedicatedUrl) { }

    public BacktestingNatsOptions(ReplayGeneration generation, ReplayTimeProvider clock, NatsConnectionManager connection,
        ReplayCausalWorkRegistry? work, string dedicatedUrl)
    {
        RequireDedicatedUrl(dedicatedUrl);
        this.dedicatedUrl = dedicatedUrl;
        ArgumentNullException.ThrowIfNull(generation); ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(connection);
        if (generation != clock.Identity) throw new InvalidOperationException("REPLAY.GENERATION_FENCED");
        work?.RequireClock(clock);
        this.connection = connection; this.clock = clock; this.work = work;
    }

    NatsConnectionManager INatsRuntimeBinding.ConnectionManager => connection;
    TimeProvider INatsRuntimeBinding.BusinessClock => clock;
    TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayCausalMessageTracker? INatsRuntimeBinding.ReplayWork => work;

    public string Url
    {
        get => dedicatedUrl;
        set { if (!string.Equals(value, dedicatedUrl, StringComparison.Ordinal)) throw new InvalidOperationException("BACKTESTING.NATS_TARGET_CANNOT_CHANGE"); }
    }
    public static void RequireDedicatedUrl(string? value)
    {
        if (value is not (DedicatedUrl or IsolatedQualificationUrl))
            throw new InvalidOperationException("BACKTESTING.EXPLICIT_DEDICATED_NATS_TARGET_REQUIRED");
    }
    public string QueueGroup { get; set; } = "ifm-backtest-worker";
    public JsonSerializerOptions JsonSerializerOptions { get; set; } = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public string SubjectPrefix { get; set; } = string.Empty;
    public string StreamName { get; set; } = string.Empty;
    public string DurableConsumerName { get; set; } = string.Empty;
    public string FilterSubject { get; set; } = string.Empty;
    public int DispatcherCount { get; set; } = 4;
    public int DispatcherCapacity { get; set; } = 256;
    public int SubscriptionCapacity { get; set; } = 1024;
    public bool UseOwnedCommandPayloads { get => true; set => RequireOwned(value); }
    public bool UseOwnedQueryPayloads { get => true; set => RequireOwned(value); }
    public bool UseOwnedRealtimePayloads { get => true; set => RequireOwned(value); }
    // Preserve enforced application delivery semantics. Commands, queries and
    // functions require a reply; protected realtime source inputs retain the
    // transport's existing required-input admission path.
    public Dictionary<ActorType, CoreNatsTrafficClass> FireAndForgetTraffic { get; set; } = new()
    {
        [ActorType.Command] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Query] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Function] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Notify] = CoreNatsTrafficClass.Optional,
        [ActorType.Realtime] = CoreNatsTrafficClass.Optional
    };
    public int MaxAckPending { get; set; } = 1024;
    public int MaxMessages { get; set; } = 256;
    public int ThresholdMessages { get; set; } = 128;
    public bool UseOwnedEventPayloads { get => true; set => RequireOwned(value); }
    static void RequireOwned(bool value)
    {
        if (!value) throw new InvalidOperationException("BACKTESTING.OWNED_DELIVERY_REQUIRED");
    }
}
