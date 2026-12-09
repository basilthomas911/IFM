using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

/// <summary>Resolves the current assigned ES bundle through one fresh owning query, never caller-selected child versions.</summary>
[MessagePackObject(AllowPrivate=true)]
public sealed record GetAssignedEsDailyPublicationBundleQuery:IQuery<AssignedEsDailyPublicationBundle>
{
    public GetAssignedEsDailyPublicationBundleQuery(){}
    [SerializationConstructor]
    public GetAssignedEsDailyPublicationBundleQuery(ActorSubject subject,IActorEntityId entityId,ParameterAssignmentScope? scope)
    {Subject=subject;EntityId=entityId;Scope=scope;}
    public const string Actor="ParameterSetQuery";
    public const string Verb="GetAssignedEsDailyPublicationBundle";
    [Key(0)]public ActorSubject Subject{get;init;}
    [Key(1)]public IActorEntityId EntityId{get;init;}=ActorEntityId.Default;
    [Key(2)]public ParameterAssignmentScope? Scope{get;init;}
    [IgnoreMember]public int ErrorCode{get;init;}=33101;
    [IgnoreMember]public string? QueryParams{get;init;}
}
