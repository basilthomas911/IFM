using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Query;

public interface IEsDailySnapshotQueryContext:IQueryActorContext<EsDailySnapshotQueryActor>
{
 IEsDailyPresentationReader Reader{get;}
 ILogger<EsDailySnapshotQueryActor> Logger{get;}
}
public sealed class EsDailySnapshotQueryContext(IActorSupervisor supervisor,ILogger<EsDailySnapshotQueryActor> logger)
 : QueryActorContext(supervisor,new ActorMailboxId(ActorType.Query,EsDailySnapshotQueryActor.ActorName)),IEsDailySnapshotQueryContext
{
 public IEsDailyPresentationReader Reader=>Container.Resolve<IEsDailyPresentationReader>()??throw new NotSupportedException("Snapshot readonly presentation query is not configured.");
 public ILogger<EsDailySnapshotQueryActor> Logger{get;}=logger;
}
/// <summary>New explicit readonly ES/Daily route. Never hydrates a legacy workflow or invokes an evaluator.</summary>
public sealed class EsDailySnapshotQueryActor(IQueryActorContext<EsDailySnapshotQueryActor> actorContext)
 : BaseQueryActor<EsDailySnapshotQueryActor>(actorContext,Require(actorContext).Logger)
{
 public const string ActorName=GetEsDailyPresentationQuery.Actor;
 readonly IEsDailySnapshotQueryContext services=Require(actorContext);
 static readonly IReadOnlyDictionary<string,Func<IActorMessage,IQuery>> parse=new Dictionary<string,Func<IActorMessage,IQuery>>(StringComparer.Ordinal)
 { [GetEsDailyPresentationQuery.Verb]=message=>message.AsQuery<GetEsDailyPresentationQuery,EsDailyPresentationEnvelope>()! };
 protected override IQuery ParseMessage(IQueryActorContext<EsDailySnapshotQueryActor> context,IActorMessage message)=>ParseMappedQuery(context,message,parse);
 protected override ValueTask ReceiveAsync(IQueryActorContext<EsDailySnapshotQueryActor> context,IQuery query)=>ReceiveAsync(context,query,CancellationToken.None);
 protected override async ValueTask ReceiveAsync(IQueryActorContext<EsDailySnapshotQueryActor> context,IQuery query,CancellationToken token)
 {
  if(query is not GetEsDailyPresentationQuery request)throw new NotSupportedException("Unsupported snapshot presentation query.");
  var result=await services.Reader.ReadAsync(request,token).ConfigureAwait(false);
  await context.ReplyAsync(query.Subject.ThreadId,query.Subject.Verb,new ServiceResult<EsDailyPresentationEnvelope>(result)).ConfigureAwait(false);
 }
 static readonly IReadOnlyDictionary<Type,QueryExceptionHandler> errors=CreateQueryExceptionMap([typeof(GetEsDailyPresentationQuery)]);
 protected override ValueTask OnExceptionAsync(IQueryActorContext<EsDailySnapshotQueryActor> context,ActorThreadId threadId,IQuery query,string verb,Exception error)=>ExceptionMappedQueryAsync(context,threadId,query,verb,error,errors);
 static IEsDailySnapshotQueryContext Require(IQueryActorContext<EsDailySnapshotQueryActor> context)=>context as IEsDailySnapshotQueryContext??throw new ArgumentException("Snapshot query context required.",nameof(context));
}
