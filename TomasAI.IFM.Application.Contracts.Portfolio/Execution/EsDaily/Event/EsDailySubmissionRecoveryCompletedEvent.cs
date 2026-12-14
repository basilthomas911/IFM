using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Off-path committed owner fence head, retained even if the private submission tail is lost.</summary>
[MessagePackObject]
public sealed record EsDailySubmissionRecoveryCompletedEvent : IEvent
{
    [Key(0)] public Guid Id { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public string AggregateId { get; init; } = string.Empty;
    [Key(5)] public string EventSource { get; init; } = ArmEsDailyExecutionCommand.Actor;
    [Key(6)] public DateTime ReceivedOn { get; init; }
    [Key(7)] public Guid GrantId { get; init; }
    [Key(8)] public Guid OwnerGeneration { get; init; }
    [Key(9)] public long BrokerOwnerEpoch { get; init; }
    [Key(10)] public long BrokerCommitRevision { get; init; }
    [Key(11)] public Guid RecoveryRequestId { get; init; }
    [Key(12)] public long ExpectedPreviousBrokerOwnerEpoch { get; init; }
    [IgnoreMember] public string UserName => "PortfolioFinancial";
    [IgnoreMember] public string EventName => nameof(EsDailySubmissionRecoveryCompletedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
