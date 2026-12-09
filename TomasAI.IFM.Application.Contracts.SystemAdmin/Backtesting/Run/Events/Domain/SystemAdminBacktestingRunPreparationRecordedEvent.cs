using MessagePack;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;

/// <summary>Complete operational state replacement committed before reset/replay effects.</summary>
[MessagePackObject]
public sealed record SystemAdminBacktestingRunPreparationRecordedEvent : IEvent<BacktestingRunId>
{
    public const string Actor = "SystemAdminBacktestingRunEvent";
    public const string Verb = "SystemAdminBacktestingRunPreparationRecorded";
    [Key(0)] public ActorSubject Subject { get; init; } = default!;
    [Key(1)] public Guid Id { get; init; } = Guid.NewGuid();
    [Key(2)] public long EventId { get; init; }
    [Key(3)] public Guid CommandId { get; init; }
    [Key(4)] public BacktestingRunId EntityId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public BacktestingRun? Run { get; init; }
    [IgnoreMember] public string EventName => nameof(SystemAdminBacktestingRunPreparationRecordedEvent);
    [IgnoreMember] public string UserName => "BacktestingControl";
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
