using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Host-only grant installation. It never arms a physical owner or substitutes for broker recovery.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record PrepareEsDailyExecutionGrantCommand : IEsDailyExecutionCommand
{
    public const string Actor = ArmEsDailyExecutionCommand.Actor;
    public const string Verb = "PrepareEsDailyExecutionGrant";
    public PrepareEsDailyExecutionGrantCommand() { }
    [SerializationConstructor]
    public PrepareEsDailyExecutionGrantCommand(Guid commandId, ActorSubject subject, bool postEvents, ActorEntityId entityId,
        int errorCode, BoundedContextName routeTo, Guid ownerGeneration, EsDailyExecutionGrant? grant, EsDailyStandingGrantRetiredEvent? retirement)
    { CommandId = commandId; Subject = subject; PostEvents = postEvents; EntityId = entityId; ErrorCode = errorCode;
        RouteTo = routeTo; OwnerGeneration = ownerGeneration; Grant = grant; Retirement = retirement; }
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public ActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(4)] public int ErrorCode { get; init; } = 34900;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.PortfolioBoundedContext;
    [Key(6)] public Guid OwnerGeneration { get; init; }
    [Key(7)] public EsDailyExecutionGrant? Grant { get; init; }
    [Key(8)] public EsDailyStandingGrantRetiredEvent? Retirement { get; init; }
    [IgnoreMember] public string CommandName => nameof(PrepareEsDailyExecutionGrantCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
}
