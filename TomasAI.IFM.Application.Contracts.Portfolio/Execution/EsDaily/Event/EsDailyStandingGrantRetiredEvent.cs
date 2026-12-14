using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

[MessagePackObject]
public sealed record EsDailyStandingGrantRetiredEvent : IFinancialCompletedEvent
{
    [Key(0)] public Guid Id { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public Guid OperationId { get; init; }
    [Key(5)] public int PortfolioId { get; init; }
    [Key(6)] public string InputHash { get; init; } = string.Empty;
    [Key(7)] public DateTime CommittedAtUtc { get; init; }
    [Key(8)] public string AggregateId { get; init; } = string.Empty;
    [Key(9)] public string EventSource { get; init; } = IssueEsDailyStandingGrantCommand.Actor;
    [Key(10)] public DateTime ReceivedOn { get; init; }
    [Key(11)] public EsDailyExecutionGrant Grant { get; init; } = new();
    [Key(12)] public long FinancialRevision { get; init; }
    [Key(13)] public long BrokerOwnerEpoch { get; init; }
    [Key(14)] public long BrokerCommitRevision { get; init; }
    [Key(15)] public Guid RetirementIntentId { get; init; }
    [IgnoreMember] public string UserName => "PortfolioFinancial";
    [IgnoreMember] public string EventName => nameof(EsDailyStandingGrantRetiredEvent);
    [IgnoreMember] public EventType EventType => EventType.CompletedEvent;
}
