using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public sealed record EsDailyCapacitySettlement([property: Key(0)] Guid DecisionId, [property: Key(1)] long SourceEventLogId,
    [property: Key(2)] long SourceStreamVersion, [property: Key(3)] Guid SourceEventId);

[MessagePackObject]
public sealed record SettleEsDailyCapacityCommand : ICommand<EsDailySessionEntityId>
{
    public const string Actor = ActivateEsDailySessionCommand.Actor;
    public const string Verb = "SettleEsDailyCapacity";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; }
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 21913;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public long ExpectedRevision { get; init; }
    [Key(7)] public EsDailyCapacitySettlement Settlement { get; init; } = default!;
    [IgnoreMember] public string CommandName => nameof(SettleEsDailyCapacityCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}
