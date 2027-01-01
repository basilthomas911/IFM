using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>One application transport namespace and connection. Message origins, not subscriptions, select a Run.</summary>
public sealed class BacktestingResidentNatsOptions : INatsProducerOptions, INatsConsumerOptions,
    INatsJetStreamProducerOptions, INatsJetStreamConsumerOptions, INatsRuntimeBinding
{
    readonly string url, subjectPrefix, stream, durable;
    public BacktestingResidentNatsOptions(Guid applicationId, ResidentReplayTimeProvider clock,
        ResidentReplayRunRouter router, NatsConnectionManager connection, string url)
    {
        if (applicationId == Guid.Empty) throw new ArgumentException("An application transport identity is required.", nameof(applicationId));
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(router); ArgumentNullException.ThrowIfNull(connection);
        BacktestingNatsOptions.RequireDedicatedUrl(url);
        clock.RequireRouter(router);
        this.url = url; ConnectionManager = connection; BusinessClock = clock; ReplayWork = router;
        var suffix = applicationId.ToString("N"); subjectPrefix = "ifm.backtest." + suffix;
        stream = "ifm_backtest_" + suffix; durable = "ifm_backtest_" + suffix;
        QueueGroup = "ifm-backtest-resident-" + suffix;
    }
    public NatsConnectionManager ConnectionManager { get; }
    public TimeProvider BusinessClock { get; }
    public IReplayCausalMessageTracker ReplayWork { get; }
    public string Url { get => url; set => RequireSame(value, url); }
    public string SubjectPrefix { get => subjectPrefix; set => RequireSame(value, subjectPrefix); }
    public string StreamName { get => stream; set => RequireSame(value, stream); }
    public string DurableConsumerName { get => durable; set => RequireSame(value, durable); }
    public string QueueGroup { get; set; }
    public JsonSerializerOptions JsonSerializerOptions { get; set; } = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public string FilterSubject { get; set; } = string.Empty;
    public int DispatcherCount { get; set; } = 4;
    public int DispatcherCapacity { get; set; } = 256;
    public int SubscriptionCapacity { get; set; } = 1024;
    public int MaxAckPending { get; set; } = 1024;
    public int MaxMessages { get; set; } = 256;
    public int ThresholdMessages { get; set; } = 128;
    public bool UseOwnedCommandPayloads { get => true; set => RequireOwned(value); }
    public bool UseOwnedQueryPayloads { get => true; set => RequireOwned(value); }
    public bool UseOwnedRealtimePayloads { get => true; set => RequireOwned(value); }
    public bool UseOwnedEventPayloads { get => true; set => RequireOwned(value); }
    public Dictionary<ActorType, CoreNatsTrafficClass> FireAndForgetTraffic { get; set; } = new()
    {
        [ActorType.Command] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Query] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Function] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Notify] = CoreNatsTrafficClass.Optional,
        [ActorType.Realtime] = CoreNatsTrafficClass.Optional
    };
    static void RequireSame(string actual, string expected)
    {
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
            throw new InvalidOperationException("BACKTEST.RESIDENT.NATS_APPLICATION_NAMESPACE_IS_FIXED");
    }
    static void RequireOwned(bool owned)
    {
        if (!owned) throw new InvalidOperationException("BACKTESTING.OWNED_DELIVERY_REQUIRED");
    }
}
