using System.Collections.Frozen;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;
namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query.Actor;
/// <summary>Routes scheduled task queries exclusively through persisted read models and timing preview.</summary>
public sealed class SystemAdminBacktestingRunQueryActor(IQueryActorContext<SystemAdminBacktestingRunQueryActor> context)
    : BaseQueryActor<SystemAdminBacktestingRunQueryActor>(context, ((SystemAdminBacktestingRunQueryContext)context).Logger)
{
    public const string Actor = "SystemAdminBacktestingRunQuery";
    private readonly SystemAdminBacktestingRunQueryContext _owner = (SystemAdminBacktestingRunQueryContext)context;
    /// <summary>Gets all supported query types.</summary>
    public static IReadOnlyCollection<Type> SupportedQueryTypes =>CachedSupportedQueryTypes.Value;
    private static readonly IReadOnlyDictionary<string, Func<IActorMessage, IQuery>> _parseMap = new Dictionary<string, Func<IActorMessage, IQuery>>(StringComparer.Ordinal)
    {
        [GetSystemAdminBacktestingRunQuery.Verb] = message => message.AsQuery<GetSystemAdminBacktestingRunQuery, BacktestingRun>()!,
        [GetSystemAdminBacktestingOperationQuery.Verb] = message => message.AsQuery<GetSystemAdminBacktestingOperationQuery, BacktestingRun>()!,
        [GetSystemAdminBacktestingStatusQuery.Verb] = message => message.AsQuery<GetSystemAdminBacktestingStatusQuery, BacktestingControlStatus>()!,
    }.ToFrozenDictionary();
    private static readonly IReadOnlyDictionary<Type, Func<IQuery, SystemAdminBacktestingRunQueryContext, IQueryActorContext<SystemAdminBacktestingRunQueryActor>, CancellationToken, ValueTask>> _receiveMap = new Dictionary<Type, Func<IQuery, SystemAdminBacktestingRunQueryContext, IQueryActorContext<SystemAdminBacktestingRunQueryActor>, CancellationToken, ValueTask>>
    {
        [typeof(GetSystemAdminBacktestingRunQuery)] = static async (query, owner, context, token) =>
        {
            var result = await ((GetSystemAdminBacktestingRunQuery)query).ExecuteAsync(owner.ReadStore, token).ConfigureAwait(false);
            await context.ReplyAsync(query.Subject.ThreadId, query.Subject.Verb, result).ConfigureAwait(false);
        },
        [typeof(GetSystemAdminBacktestingOperationQuery)] = static async (query, owner, context, token) =>
        {
            var result = await ((GetSystemAdminBacktestingOperationQuery)query).ExecuteAsync(owner.ReadStore, token).ConfigureAwait(false);
            await context.ReplyAsync(query.Subject.ThreadId, query.Subject.Verb, result).ConfigureAwait(false);
        },
        [typeof(GetSystemAdminBacktestingStatusQuery)] = static async (query, owner, context, token) =>
        {
            var result = await ((GetSystemAdminBacktestingStatusQuery)query).ExecuteAsync(owner.ReadStore, token).ConfigureAwait(false);
            await context.ReplyAsync(query.Subject.ThreadId, query.Subject.Verb, result).ConfigureAwait(false);
        },
    }.ToFrozenDictionary();
    private static readonly IReadOnlyDictionary<Type, QueryExceptionHandler> _exceptionMap = CreateQueryExceptionMap(_receiveMap.Keys);
    /// <inheritdoc />
    protected override IQuery ParseMessage(IQueryActorContext<SystemAdminBacktestingRunQueryActor> context, IActorMessage message) => ParseMappedQuery(context, message, _parseMap);
    /// <inheritdoc />
    protected override ValueTask ReceiveAsync(IQueryActorContext<SystemAdminBacktestingRunQueryActor> context, IQuery query) => ReceiveAsync(context, query, CancellationToken.None);
    /// <inheritdoc />
    protected override ValueTask ReceiveAsync(IQueryActorContext<SystemAdminBacktestingRunQueryActor> context, IQuery query, CancellationToken cancellationToken) => ResolveMappedQueryHandler(query, _receiveMap)(query, _owner, context, cancellationToken);
    /// <inheritdoc />
    protected override ValueTask OnExceptionAsync(IQueryActorContext<SystemAdminBacktestingRunQueryActor> context, ActorThreadId threadId, IQuery query, string verb, Exception ex) => ExceptionMappedQueryAsync(context, threadId, query, verb, ex, _exceptionMap);
private static readonly System.Lazy<IReadOnlyCollection<Type>> CachedSupportedQueryTypes = new(() => System.Array.AsReadOnly(_receiveMap.Keys.ToArray()), System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
}
