using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public sealed record EsDailyGuardCalibration([property: Key(0)] Guid Id, [property: Key(1)] long HistoryRevision,
    [property: Key(2)] DateOnly[] ExpectedSessions, [property: Key(3)] EsDailyGuardSnapshot Guard);

[MessagePackObject]
public sealed record CalculateEsDailyGuardCommand : ICommand<EsDailyHistoryEntityId>
{
    public const string Actor = AcceptEsDailyHistorySessionCommand.Actor;
    public const string Verb = "CalculateEsDailyGuard";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailyHistoryEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 21902;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public long ExpectedRevision { get; init; }
    [Key(7)] public DateOnly ForecastMonth { get; init; }
    [Key(8)] public DateOnly[] ExpectedSessions { get; init; } = [];
    [IgnoreMember] public string CommandName => nameof(CalculateEsDailyGuardCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

[MessagePackObject]
public sealed record EsDailyGuardCalibratedEvent : IEvent<EsDailyHistoryEntityId>
{
    public const string Actor = EsDailyHistoryStateSnapshottedEvent.Actor;
    public const string Verb = "GuardCalibrated";
    [Key(0)] public ActorSubject Subject { get; init; } = default!;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public EsDailyHistoryEntityId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public EsDailyGuardCalibration Calibration { get; init; } = default!;
    [IgnoreMember] public string UserName => "";
    [IgnoreMember] public string EventName => nameof(EsDailyGuardCalibratedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
