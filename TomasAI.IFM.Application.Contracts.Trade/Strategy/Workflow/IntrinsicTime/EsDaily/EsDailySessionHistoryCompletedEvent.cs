using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public readonly record struct EsDailySessionEntityId([property: Key(0)] Guid ScopeId, [property: Key(1)] DateOnly Date,
    [property: Key(2)] string Contract, [property: Key(3)] string SourceLineage) : IActorEntityId
{
    public string Format() => $"{ScopeId:N}/{Date:yyyy-MM-dd}/{Contract}/{SourceLineage}";
    [IgnoreMember] public string CommandStream => new ActorSubject(ActorType.Command, "EsDailyStrategySessionCommand", "Complete", Format()).StreamId;
    [IgnoreMember] public EsDailyHistoryEntityId HistoryId => new(ScopeId, SourceLineage);
}

/// <summary>Session-owner completion; receipt metadata is taken from the committed source row, never supplied by a projection.</summary>
[MessagePackObject]
public sealed record EsDailySessionHistoryCompletedEvent : IEvent<EsDailySessionEntityId>
{
    public const string Actor = "EsDailyStrategySession";
    public const string Verb = "HistoryCompleted";
    [Key(0)] public ActorSubject Subject { get; init; } = default!;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public EsDailyHistorySession Summary { get; init; } = new();
    [IgnoreMember] public string UserName => "";
    [IgnoreMember] public string EventName => nameof(EsDailySessionHistoryCompletedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
