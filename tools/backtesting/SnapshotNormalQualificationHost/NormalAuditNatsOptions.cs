using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;

namespace Ifm.SnapshotNormalQualification;

public sealed record NormalAuditTransportLimits(int DispatcherCount, int DispatcherCapacity, int SubscriptionCapacity,
    int MaxAckPending, int MaxMessages, int ThresholdMessages)
{
    public void Validate(SupervisionProfile resources)
    {
        if (DispatcherCount < 1 || DispatcherCount > resources.InFlight || DispatcherCapacity < 1
            || SubscriptionCapacity < 1 || MaxAckPending < 1 || MaxMessages < 1 || ThresholdMessages < 1
            || (long)DispatcherCount * DispatcherCapacity > resources.QueueItems
            || SubscriptionCapacity > resources.QueueItems || MaxAckPending > resources.QueueItems
            || MaxMessages > MaxAckPending || ThresholdMessages > MaxMessages)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.FINITE_TRANSPORT_LIMITS");
    }
}

/// <summary>Actual framework options/connection ownership; no replay clock, invented readiness or public credentials.</summary>
public sealed class NormalAuditNatsOptions : INatsProducerOptions, INatsConsumerOptions,
    INatsJetStreamProducerOptions, INatsJetStreamConsumerOptions, INatsRuntimeBinding
{
    readonly string endpoint;
    public NormalAuditNatsOptions(string endpoint, NatsConnectionManager connection, TimeProvider physicalClock,
        NormalAuditTransportLimits limits, SupervisionProfile resources)
    {
        if (endpoint != "nats://127.0.0.1:14222") throw new InvalidDataException("NORMAL.AUDIT_PROBE.PRIVATE_NATS_ENDPOINT");
        limits.Validate(resources);
        if (physicalClock is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.PHYSICAL_CLOCK_REQUIRED");
        this.endpoint = endpoint; ConnectionManager = connection; BusinessClock = physicalClock;
        DispatcherCount = limits.DispatcherCount; DispatcherCapacity = limits.DispatcherCapacity;
        SubscriptionCapacity = limits.SubscriptionCapacity; MaxAckPending = limits.MaxAckPending;
        MaxMessages = limits.MaxMessages; ThresholdMessages = limits.ThresholdMessages;
    }
    public NatsConnectionManager ConnectionManager { get; }
    public TimeProvider BusinessClock { get; }
    public string Url { get => endpoint; set { if (value != endpoint) throw new InvalidOperationException("NORMAL.AUDIT_PROBE.NATS_ENDPOINT_IMMUTABLE"); } }
    public string QueueGroup { get; set; } = "ifm-normal-audit-component";
    public JsonSerializerOptions JsonSerializerOptions { get; set; } = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public string SubjectPrefix { get; set; } = string.Empty;
    public string StreamName { get; set; } = string.Empty;
    public string DurableConsumerName { get; set; } = string.Empty;
    public string FilterSubject { get; set; } = string.Empty;
    public int DispatcherCount { get; set; }
    public int DispatcherCapacity { get; set; }
    public int SubscriptionCapacity { get; set; }
    public int MaxAckPending { get; set; }
    public int MaxMessages { get; set; }
    public int ThresholdMessages { get; set; }
    public bool UseOwnedCommandPayloads { get; set; } = true;
    public bool UseOwnedQueryPayloads { get; set; } = true;
    public bool UseOwnedRealtimePayloads { get; set; } = true;
    public bool UseOwnedEventPayloads { get; set; } = true;
    public Dictionary<ActorType, CoreNatsTrafficClass> FireAndForgetTraffic { get; set; } = new()
    {
        [ActorType.Command] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Query] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Function] = CoreNatsTrafficClass.RequestReplyOnly,
        [ActorType.Notify] = CoreNatsTrafficClass.Optional,
        [ActorType.Realtime] = CoreNatsTrafficClass.Optional
    };
}
