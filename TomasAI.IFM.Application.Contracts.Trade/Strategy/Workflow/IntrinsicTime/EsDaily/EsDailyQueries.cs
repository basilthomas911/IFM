using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public sealed record GetEsDailySessionQuery : IQuery<EsDailySessionDefinition>
{
    public const string Actor = "EsDailyStrategyQuery";
    public const string Verb = "GetEsDailySession";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public IActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(2)] public EsDailySessionEntityId Session { get; init; }
    [IgnoreMember] public int ErrorCode { get; init; } = 21920;
    [IgnoreMember] public string? QueryParams { get; init; }
}

[MessagePackObject]
public sealed record GetEsDailyHistoryQuery : IQuery<EsDailyHistoryDefinition>
{
    public const string Actor = GetEsDailySessionQuery.Actor;
    public const string Verb = "GetEsDailyHistory";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public IActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(2)] public EsDailyHistoryEntityId History { get; init; }
    [IgnoreMember] public int ErrorCode { get; init; } = 21921;
    [IgnoreMember] public string? QueryParams { get; init; }
}
