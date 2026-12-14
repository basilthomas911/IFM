using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Durable off-path recovery request before advancing the broker fence; not a completed retirement.</summary>
[MessagePackObject]
public sealed record EsDailyStandingGrantRetirementRequestedEvent : IEvent
{
    [Key(0)] public Guid Id { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public string AggregateId { get; init; } = string.Empty;
    [Key(5)] public string EventSource { get; init; } = IssueEsDailyStandingGrantCommand.Actor;
    [Key(6)] public DateTime ReceivedOn { get; init; }
    [Key(7)] public Guid OperationId { get; init; }
    [Key(8)] public string InputHash { get; init; } = string.Empty;
    [Key(9)] public EsDailyExecutionGrant Grant { get; init; } = new();
    [Key(10)] public long ExpectedBrokerOwnerEpoch { get; init; }
    [Key(11)] public long MinimumBrokerCommitRevision { get; init; }
    [Key(12)] public int MaximumRecoveryRecords { get; init; }
    [IgnoreMember] public string UserName => "PortfolioFinancial";
    [IgnoreMember] public string EventName => nameof(EsDailyStandingGrantRetirementRequestedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
