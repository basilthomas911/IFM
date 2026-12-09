using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

/// <summary>A fresh exact-reference read. Status and publication times remain authoritative output.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record GetParameterSetVersionQuery : IQuery<ParameterSetVersion?>
{
    /// <summary>Creates an empty query for serialization.</summary>
    public GetParameterSetVersionQuery() { }
    /// <summary>Rehydrates the permanent numeric-key wire fields.</summary>
    /// <param name="subject">The owning query subject.</param>
    /// <param name="entityId">The owning query entity.</param>
    /// <param name="reference">The complete exact version reference.</param>
    [SerializationConstructor]
    public GetParameterSetVersionQuery(ActorSubject subject, IActorEntityId entityId, ParameterVersionRef? reference)
    { Subject = subject; EntityId = entityId; Reference = reference; }
    public const string Actor = "ParameterSetQuery";
    public const string Verb = "GetParameterSetVersion";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public IActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(2)] public ParameterVersionRef? Reference { get; init; }
    [IgnoreMember] public int ErrorCode { get; init; } = 33101;
    [IgnoreMember] public string? QueryParams { get; init; }
}
