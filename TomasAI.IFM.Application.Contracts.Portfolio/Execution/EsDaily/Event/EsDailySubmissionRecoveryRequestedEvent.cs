using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Committed off-path fence request. Retrying after a crash reuses Id; this is not a submission outcome.</summary>
[MessagePackObject]
public sealed record EsDailySubmissionRecoveryRequestedEvent : IEvent
{
    [Key(0)] public Guid Id { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public string AggregateId { get; init; } = string.Empty;
    [Key(5)] public string EventSource { get; init; } = ArmEsDailyExecutionCommand.Actor;
    [Key(6)] public DateTime ReceivedOn { get; init; }
    [Key(7)] public EsDailyExecutionGrant Grant { get; init; } = new();
    [Key(8)] public long ExpectedBrokerOwnerEpoch { get; init; }
    [Key(9)] public long MinimumBrokerCommitRevision { get; init; }
    [Key(10)] public int MaximumRecoveryRecords { get; init; }
    [Key(11)] public long InspectedBrokerGeneration { get; init; }
    [Key(12)] public long InspectedBrokerCommitRevision { get; init; }
    [Key(13)] public DateTime BrokerOwnershipObservedAtUtc { get; init; }
    [IgnoreMember] public string UserName => "PortfolioFinancial";
    [IgnoreMember] public string EventName => nameof(EsDailySubmissionRecoveryRequestedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
