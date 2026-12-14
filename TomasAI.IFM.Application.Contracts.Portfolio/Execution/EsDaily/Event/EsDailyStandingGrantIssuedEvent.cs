using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Committed financial envelope ownership, separate from a per-order capacity reservation.</summary>
[MessagePackObject]
public sealed record EsDailyStandingGrantIssuedEvent : IFinancialCompletedEvent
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
    [IgnoreMember] public string UserName => "PortfolioFinancial";
    [IgnoreMember] public string EventName => nameof(EsDailyStandingGrantIssuedEvent);
    [IgnoreMember] public EventType EventType => EventType.CompletedEvent;

    public EsDailyExecutionGrant ToCommittedGrant() => EventId > 0
        ? Grant with { CommittedEventId = EventId }
        : throw new InvalidOperationException("A standing grant cannot arm execution before its source commit.");
}
