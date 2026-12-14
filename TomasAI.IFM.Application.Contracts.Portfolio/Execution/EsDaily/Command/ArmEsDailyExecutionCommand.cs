using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Concrete submission-owner command; permanent numeric wire keys.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record ArmEsDailyExecutionCommand : IEsDailyExecutionCommand
{
    public const string Actor = "EsDailyTradeExecutionCommand";
    public const string Verb = "ArmEsDailyExecution";
    public ArmEsDailyExecutionCommand() { }
    [SerializationConstructor]
    public ArmEsDailyExecutionCommand(Guid commandId, ActorSubject subject, bool postEvents, ActorEntityId entityId, int errorCode, BoundedContextName routeTo, Guid ownerGeneration, EsDailyExecutionGrant? grant, long brokerOwnerEpoch, long recoveryCommitRevision)
    {
        CommandId = commandId;
        Subject = subject;
        PostEvents = postEvents;
        EntityId = entityId;
        ErrorCode = errorCode;
        RouteTo = routeTo;
        OwnerGeneration = ownerGeneration;
        Grant = grant;
        BrokerOwnerEpoch = brokerOwnerEpoch;
        RecoveryCommitRevision = recoveryCommitRevision;
    }
    [Key(0)] public Guid CommandId { get; init; } = Guid.Empty;
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public ActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(4)] public int ErrorCode { get; init; } = 34900;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.PortfolioBoundedContext;
    [Key(6)] public Guid OwnerGeneration { get; init; } = Guid.Empty;
    [Key(7)] public EsDailyExecutionGrant? Grant { get; init; } = null;
    [Key(8)] public long BrokerOwnerEpoch { get; init; } = 0;
    [Key(9)] public long RecoveryCommitRevision { get; init; } = 0;
    [IgnoreMember] public string CommandName => nameof(ArmEsDailyExecutionCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
}
