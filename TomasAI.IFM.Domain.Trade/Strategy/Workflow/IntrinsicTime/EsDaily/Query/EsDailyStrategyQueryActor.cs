using System.Collections.Frozen;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Query;

/// <summary>Queries committed source views only. Reading never calculates, publishes or activates business state.</summary>
public sealed class EsDailyStrategyQueryActor(IQueryActorContext<EsDailyStrategyQueryActor> context)
    : BaseQueryActor<EsDailyStrategyQueryActor>(context, Typed(context).Logger)
{
    public const string ActorName = GetEsDailySessionQuery.Actor;
    readonly IEsDailyStrategyQueryContext services = Typed(context);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, IQuery>> _parseMap = new Dictionary<string, Func<IActorMessage, IQuery>>(StringComparer.Ordinal)
    {
        [GetEsDailySessionQuery.Verb] = message => message.AsQuery<GetEsDailySessionQuery, EsDailySessionDefinition>()!,
        [GetEsDailyHistoryQuery.Verb] = message => message.AsQuery<GetEsDailyHistoryQuery, EsDailyHistoryDefinition>()!
    }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<IEsDailyStrategyQueryContext, IQueryActorContext<EsDailyStrategyQueryActor>, IQuery, CancellationToken, ValueTask>> _receiveMap =
        new Dictionary<Type, Func<IEsDailyStrategyQueryContext, IQueryActorContext<EsDailyStrategyQueryActor>, IQuery, CancellationToken, ValueTask>>
    {
        [typeof(GetEsDailySessionQuery)] = static async (services, context, query, token) =>
        {
            var request = (GetEsDailySessionQuery)query;
            if (!request.Session.HistoryId.IsValid || query.Subject.EntityId != request.Session.Format())
                throw new ArgumentException("ES_DAILY.QUERY_SCOPE_INVALID");
            var state = await services.Source.SessionAsync(request.Session, token).ConfigureAwait(false)
                ?? throw new KeyNotFoundException("ES_DAILY.SESSION_NOT_FOUND");
            await context.ReplyAsync(query.Subject.ThreadId, query.Subject.Verb, new ServiceOk<EsDailySessionDefinition>(state)).ConfigureAwait(false);
        },
        [typeof(GetEsDailyHistoryQuery)] = static async (services, context, query, token) =>
        {
            var request = (GetEsDailyHistoryQuery)query;
            if (!request.History.IsValid || query.Subject.EntityId != request.History.Format())
                throw new ArgumentException("ES_DAILY.QUERY_SCOPE_INVALID");
            var state = await services.Source.HistoryAsync(request.History, token).ConfigureAwait(false)
                ?? throw new KeyNotFoundException("ES_DAILY.HISTORY_NOT_FOUND");
            await context.ReplyAsync(query.Subject.ThreadId, query.Subject.Verb, new ServiceOk<EsDailyHistoryDefinition>(state)).ConfigureAwait(false);
        }
    }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, QueryExceptionHandler> _exceptionMap = CreateQueryExceptionMap(_receiveMap.Keys);
    protected override IQuery ParseMessage(IQueryActorContext<EsDailyStrategyQueryActor> context, IActorMessage message) => ParseMappedQuery(context, message, _parseMap);
    protected override ValueTask ReceiveAsync(IQueryActorContext<EsDailyStrategyQueryActor> context, IQuery query) => ReceiveAsync(context, query, default);
    protected override ValueTask ReceiveAsync(IQueryActorContext<EsDailyStrategyQueryActor> context, IQuery query, CancellationToken token)
        => ResolveMappedQueryHandler(query, _receiveMap)(services, context, query, token);
    protected override ValueTask OnExceptionAsync(IQueryActorContext<EsDailyStrategyQueryActor> context, ActorThreadId threadId, IQuery query, string verb, Exception error)
        => ExceptionMappedQueryAsync(context, threadId, query, verb, error, _exceptionMap);
    static IEsDailyStrategyQueryContext Typed(IQueryActorContext<EsDailyStrategyQueryActor> context)
        => context as IEsDailyStrategyQueryContext ?? throw new ArgumentException("Typed ES/Daily query context required.", nameof(context));
}
