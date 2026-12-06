using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public readonly record struct EsDailyHistoryEntityId([property: Key(0)] Guid ScopeId, [property: Key(1)] string SourceLineage) : IActorEntityId
{
    public string Format() => $"{ScopeId:N}/{SourceLineage}";
    [IgnoreMember] public bool IsValid => ScopeId != Guid.Empty && SourceLineage is "CompletedSecondBars.v1" or "RawWithInitialBarCalibration.v1";
}

public enum EsDailyHistoryClock { Bull, Bear }

[MessagePackObject]
public sealed record EsDailyHistoricalWave([property: Key(0)] EsDailyHistoryClock Clock, [property: Key(1)] int Direction,
    [property: Key(2)] long DcNs, [property: Key(3)] long EndNs, [property: Key(4)] bool ReachedExtension, [property: Key(5)] bool Resolved);

[MessagePackObject]
public sealed record EsDailyMorningHistoryRow([property: Key(0)] long DcNs, [property: Key(1)] double AtrRatio,
    [property: Key(2)] double ReversalEfficiency, [property: Key(3)] double VwapDistanceT,
    [property: Key(4)] double RthReturnT, [property: Key(5)] double? First15DownsideT);

/// <summary>Feature evidence only; contains no trade outcome, order or financial mutation.</summary>
[MessagePackObject]
public sealed record EsDailyHistorySession
{
    [Key(0)] public DateOnly Date { get; init; }
    [Key(1)] public string Contract { get; init; } = "";
    [Key(2)] public bool Eligible { get; init; }
    [Key(3)] public string EligibilityReason { get; init; } = "";
    [Key(4)] public string Root { get; init; } = "ES";
    [Key(5)] public MarketData.Analytics.Shared.TimeFrameType Horizon { get; init; } = MarketData.Analytics.Shared.TimeFrameType.Daily;
    [Key(6)] public string DetectorPolicy { get; init; } = "ES.ITI.OriginalAsymmetric.v1";
    [Key(7)] public string SourceLineage { get; init; } = "";
    [Key(8)] public long SourceOrdinal { get; init; }
    [Key(9)] public long CompletedThroughNs { get; init; }
    [Key(10)] public Guid CompletionEventId { get; init; }
    [Key(11)] public long CompletionStreamVersion { get; init; }
    [Key(12)] public EsDailyHistoricalWave[] Waves { get; init; } = [];
    [Key(13)] public EsDailyMorningHistoryRow[] MorningRows { get; init; } = [];
    [Key(14)] public long CompletionEventLogId { get; init; }
    [Key(15)] public string SourceResolution { get; init; } = "CompletedSecondBars.v1";
}

[MessagePackObject]
public sealed record EsDailyHistoryOperation([property: Key(0)] Guid CommandId, [property: Key(1)] string RequestHash)
{
    [Key(2)] public bool NativeSource { get; init; }
}

[MessagePackObject]
public sealed record EsDailyHistoryDefinition([property: Key(0)] EsDailyHistoryEntityId Id, [property: Key(1)] long Revision,
    [property: Key(2)] EsDailyHistorySession[] Sessions, [property: Key(3)] EsDailyHistoryOperation[] Operations)
{
    [Key(4)] public EsDailyGuardCalibration[] Calibrations { get; init; } = [];
}

[MessagePackObject]
public sealed record AcceptEsDailyHistorySessionCommand : ICommand<EsDailyHistoryEntityId>
{
    public const string Actor = "EsDailyStrategyHistoryCommand";
    public const string Verb = "AcceptEsDailyHistorySession";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailyHistoryEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 21901;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public long ExpectedRevision { get; init; }
    [Key(7)] public EsDailyHistorySession Session { get; init; } = new();
    [IgnoreMember] public string CommandName => nameof(AcceptEsDailyHistorySessionCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

/// <summary>Complete bounded aggregate checkpoint, written only by its command owner.</summary>
[MessagePackObject]
public sealed record EsDailyHistoryStateSnapshottedEvent : IEvent<EsDailyHistoryEntityId>
{
    public const string Actor = "EsDailyStrategyHistory";
    public const string Verb = "StateSnapshotted";
    [Key(0)] public ActorSubject Subject { get; init; } = default!;
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public EsDailyHistoryEntityId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public EsDailyHistoryDefinition Definition { get; init; } = default!;
    [IgnoreMember] public string UserName => "";
    [IgnoreMember] public string EventName => nameof(EsDailyHistoryStateSnapshottedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
