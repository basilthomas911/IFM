using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Cohesive private submission-source family; published/projected only after asynchronous source commit.</summary>
[MessagePackObject]
public sealed record EsDailyTradeExecutionChangedEvent : IEvent
{
    [Key(0)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public string AggregateId { get; init; } = string.Empty;
    [Key(5)] public string EventSource { get; init; } = "EsDailyTradeExecutionCommand";
    [Key(6)] public DateTime ReceivedOn { get; init; }
    [Key(7)] public long Revision { get; init; }
    [Key(8)] public Guid OwnerGeneration { get; init; }
    [Key(9)] public EsDailyExecutionTransition Transition { get; init; }
    [Key(10)] public EsDailyExecutionGrant? Grant { get; init; }
    [Key(11)] public long BrokerOwnerEpoch { get; init; }
    [Key(12)] public EsDailyExecutionHold? Hold { get; init; }
    [Key(13)] public Guid IntentId { get; init; }
    [Key(14)] public EsDailyExposureEvidence? Exposure { get; init; }
    [Key(15)] public string Category { get; init; } = string.Empty;
    [Key(16)] public string BrokerOrderId { get; init; } = string.Empty;
    [Key(17)] public EsDailyExecutionProposal? Proposal { get; init; }
    [Key(18)] public EsDailySubmissionRecoveryEvidence? Recovery { get; init; }
    [Key(19)] public EsDailyStandingGrantRetiredEvent? Retirement { get; init; }
    [IgnoreMember] public string UserName => "EsDailyExecution";
    [IgnoreMember] public string EventName => nameof(EsDailyTradeExecutionChangedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
