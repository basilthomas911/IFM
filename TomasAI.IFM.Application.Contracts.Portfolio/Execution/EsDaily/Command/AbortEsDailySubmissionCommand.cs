using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Concrete submission-owner command; permanent numeric wire keys.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record AbortEsDailySubmissionCommand : IEsDailyExecutionCommand
{
    public const string Actor = "EsDailyTradeExecutionCommand";
    public const string Verb = "AbortEsDailySubmission";
    public AbortEsDailySubmissionCommand() { }
    [SerializationConstructor]
    public AbortEsDailySubmissionCommand(Guid commandId, ActorSubject subject, bool postEvents, ActorEntityId entityId, int errorCode, BoundedContextName routeTo, Guid ownerGeneration, Guid intentId, string reason)
    {
        CommandId = commandId;
        Subject = subject;
        PostEvents = postEvents;
        EntityId = entityId;
        ErrorCode = errorCode;
        RouteTo = routeTo;
        OwnerGeneration = ownerGeneration;
        IntentId = intentId;
        Reason = reason;
    }
    [Key(0)] public Guid CommandId { get; init; } = Guid.Empty;
    [Key(1)] public ActorSubject Subject { get; init; } = ActorSubject.Unknown;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public ActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(4)] public int ErrorCode { get; init; } = 34900;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.PortfolioBoundedContext;
    [Key(6)] public Guid OwnerGeneration { get; init; } = Guid.Empty;
    [Key(7)] public Guid IntentId { get; init; } = Guid.Empty;
    [Key(8)] public string Reason { get; init; } = string.Empty;
    [IgnoreMember] public string CommandName => nameof(AbortEsDailySubmissionCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
}
