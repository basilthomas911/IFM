using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;

[MessagePackObject]
public sealed record GetEsDailyPresentationQuery:IQuery<EsDailyPresentationEnvelope>
{
 [IgnoreMember] public const string Actor="EsDailySnapshotQuery";
 [IgnoreMember] public const string Verb="GetPresentation";
 [IgnoreMember] public const int ErrorId=25041;
 [Key(0)] public ActorSubject Subject{get;init;}
 [Key(1)] public IActorEntityId EntityId{get;init;}=ActorEntityId.Default;
 [Key(2)] public EsDailyPresentationKind Kind{get;init;}
 [Key(3)] public string Namespace{get;init;}="";
 [Key(4)] public string EvaluationScopeId{get;init;}="";
 [Key(5)] public string Contract{get;init;}="";
 [Key(6)] public DateOnly ValueDate{get;init;}
 [Key(7)] public string AfterEvaluationId{get;init;}="";
 [Key(8)] public string? FromEventNs{get;init;}
 [Key(9)] public string? ThroughEventNs{get;init;}
 [Key(10)] public int Limit{get;init;}=20;
 [Key(11)] public Guid OriginalTriggerId{get;init;}
 [Key(12)] public string EvaluationId{get;init;}="";
 [IgnoreMember] public int ErrorCode{get;init;}=ErrorId;
 [IgnoreMember] public string? QueryParams{get;init;}
}
