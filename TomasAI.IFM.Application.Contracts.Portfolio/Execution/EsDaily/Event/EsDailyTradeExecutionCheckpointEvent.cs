using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Full private owner checkpoint. Its revision is the committed source revision, not a new effect.</summary>
[MessagePackObject]
public sealed record EsDailyTradeExecutionCheckpointEvent : IEvent
{
    [Key(0)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public string AggregateId { get; init; } = string.Empty;
    [Key(5)] public DateTime ReceivedOn { get; init; }
    [Key(6)] public long SourceRevision { get; init; }
    [Key(7)] public Guid OwnerGeneration { get; init; }
    [Key(8)] public EsDailyExecutionGrant? Grant { get; init; }
    [Key(9)] public bool Armed { get; init; }
    [Key(10)] public long BrokerOwnerEpoch { get; init; }
    [Key(11)] public EsDailyExposureEvidence? Exposure { get; init; }
    [Key(12)] public EsDailyExecutionHold[] Holds { get; init; } = [];
    [Key(13)] public Dictionary<string, string> Consumed { get; init; } = new(StringComparer.Ordinal);
    [Key(14)] public string EventSource { get; init; } = "EsDailyTradeExecutionCommand";
    [IgnoreMember] public string UserName => "EsDailyExecution";
    [IgnoreMember] public string EventName => nameof(EsDailyTradeExecutionCheckpointEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}

