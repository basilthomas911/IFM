using System.Collections.Frozen;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.Trade.Futures.Option.Realtime;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;

namespace TomasAI.IFM.Domain.Trade.Futures.Option.Realtime.Actor;
public sealed class FuturesOptionRealtimeActor(IRealtimeActorContext<FuturesOptionRealtimeActor> context) : BaseEventActor<FuturesOptionRealtimeActor>(context, ResolveContext(context).Logger)
{
    protected override bool PropagateHandlerFailures => true;
    public const string ActorName = "FuturesOptionRealtime";
    /// <summary>Reports whether position-command dispatch is making progress rather than repeatedly returning errors.</summary>
    public bool ArePositionUpdatesHealthy(DateTime nowUtc) => _runtime.RoutingProgress?.IsHealthy(nowUtc) ?? true;
    static readonly ActorTypeId TickRoute = new(ActorType.Realtime, FuturesTickTradeDataChangedEvent.Actor, FuturesTickTradeDataChangedEvent.Verb);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, IEvent>> _parseMap = new Dictionary<string, Func<IActorMessage, IEvent>>
(StringComparer.Ordinal)    {
        [FuturesTickTradeDataChangedEvent.Verb] = message => RestoreSource(message),
        [OpenPositionRoutesChangedEvent.Verb] = message => message.AsEvent<OpenPositionRoutesChangedEvent>()!
    }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, Func<IFuturesOptionRealtimeContext, IEvent, ValueTask>> _receiveMap = new Dictionary<Type, Func<IFuturesOptionRealtimeContext, IEvent, ValueTask>>
    {
        [typeof(FuturesTickTradeDataChangedEvent)] = static (runtime, @event) => ((FuturesTickTradeDataChangedEvent)@event).ExecuteAsync(runtime),
        [typeof(OpenPositionRoutesChangedEvent)] = static (runtime, @event) => ((OpenPositionRoutesChangedEvent)@event).ExecuteAsync(runtime)
    }.ToFrozenDictionary();
    readonly IFuturesOptionRealtimeContext _runtime = ResolveContext(context);
    protected override async ValueTask OnApplicationStartup(IEventActorContext<FuturesOptionRealtimeActor> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var routes = await (_runtime.DbFactory.TradeDb.GetOpenPositionRouteSnapshotAsync()).ConfigureAwait(false);
        _runtime.RouteIndex.ReplaceFromSnapshot(routes.Where(route => route.Route.TradeType is TradeStrategyKind.IronCondor or TradeStrategyKind.VerticalSpread));
        if (_runtime.RealtimeCache is { } cache)
        {
            foreach (var route in routes.Where(route => route.Route.TradeType == TradeStrategyKind.IronCondor).Select(route => route.Route).DistinctBy(route => route.StrategyPositionId))
            {
                var id = new TradeEntityId(route.PortfolioId, route.FundId, route.OrderId, route.TradeId);
                var trade = await _runtime.DbFactory.TradeDb.GetEstablishedTradeAsync(id).ConfigureAwait(false);
                var position = await _runtime.DbFactory.TradeDb.GetStrategyPositionAsync(new(id, route.StrategyPositionId)).ConfigureAwait(false);
                if (trade is not null && position is not null) cache.Register(trade, position.ValueDate).Apply(position);
            }
        }
        await OpenPositionRoutesChanged.RecoverAsync(_runtime).ConfigureAwait(false);
        await FuturesTickTradeDataChanged.RecoverAsync(_runtime).ConfigureAwait(false);
        context.AddRealtimeRouter(TickRoute, Id);
    }

    protected override ValueTask OnShutdown(IEventActorContext<FuturesOptionRealtimeActor> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.RemoveRealtimeRouter(TickRoute, Id);
        return ValueTask.CompletedTask;
    }

    protected override IEvent ParseMessage(IEventActorContext<FuturesOptionRealtimeActor> context, IActorMessage message) => ParseMappedRealtimeEvent(context, message, _parseMap);
    protected override ValueTask ReceiveAsync(IEventActorContext<FuturesOptionRealtimeActor> context, IEvent @event) => ResolveMappedEventHandler(@event, _receiveMap)(_runtime, @event);
    protected override async ValueTask OnExceptionAsync(IEventActorContext<FuturesOptionRealtimeActor> context, ActorThreadId threadId, IEvent @event, Exception ex) => await (ex.SendErrorEventAsync<TomasAI.IFM.Shared.EventModelActor.Events.EventExceptionEvent, ActorEntityId>(ErrorType.EventService, context)).ConfigureAwait(false);
    static FuturesTickTradeDataChangedEvent RestoreSource(IActorMessage message)
    {
        var source=message.AsEvent<FuturesTickTradeDataChangedEvent>()!;
        return MessageOrigins.Copy(source,source with
        {
            SourceDataset=string.IsNullOrEmpty(message.SourceDataset)?source.SourceDataset:message.SourceDataset,
            SourceGenerationId=message.SourceGenerationId==Guid.Empty?source.SourceGenerationId:message.SourceGenerationId
        });
    }
    static IFuturesOptionRealtimeContext ResolveContext(IRealtimeActorContext<FuturesOptionRealtimeActor> context) => context as IFuturesOptionRealtimeContext ?? throw new ArgumentException("Typed Futures Option realtime context required.", nameof(context));
}
