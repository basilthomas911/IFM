using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Ordered observations and native exit facts retained for actual-fill catch-up; replay never regenerates ticks.</summary>
[MessagePackObject]
public sealed record EsDailyExitSourceFrame([property: Key(0)] long Ordinal, [property: Key(1)] long EventNs,
    [property: Key(2)] decimal Price, [property: Key(3)] long Size,
    [property: Key(4)] bool BullExtension, [property: Key(5)] int BullDirection,
    [property: Key(6)] bool BearExtension, [property: Key(7)] int BearDirection)
{
    [Key(8)] public bool SourceUnqualified { get; init; }
}

[MessagePackObject]
public sealed record EsDailyFramesObservedEvent : IEvent<EsDailySessionEntityId>, IRequireDurableProjection
{
    public const string Actor = "EsDailyStrategySession";
    public const string Verb = "FramesObserved";
    [Key(0)] public ActorSubject Subject { get; init; } = default!;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public EsDailyExitSourceFrame[] Frames { get; init; } = [];
    [Key(9)] public long SessionRevision { get; init; }
    [Key(10)] public long PreviousOrdinal { get; init; }
    [Key(11)] public long PreviousNs { get; init; }
    [Key(12)] public Guid SourceEpoch { get; init; }
    [Key(13)] public EsDailyNativeSourceCursor? NativeCursor { get; init; }
    [IgnoreMember] public bool RequiresDurableProjection => true;
    [IgnoreMember] public DurableProjectionRequirement RequiredProjection => new("EsDailyStrategySessionCommandActor", "EsDailySessionEventProjector", EventProjectorStageType.ApplyProjection);
    [IgnoreMember] public string UserName => "";
    [IgnoreMember] public string EventName => nameof(EsDailyFramesObservedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
