using System.Collections.Frozen;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.Trade.Futures.Realtime;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;

namespace TomasAI.IFM.Domain.Trade.Futures.Realtime.Actor;
public sealed class FuturesRealtimeActor(IRealtimeActorContext<FuturesRealtimeActor> context) : BaseEventActor<FuturesRealtimeActor>(context, Typed(context).Logger)
{
    protected override bool PropagateHandlerFailures => true;
    public const string ActorName = "FuturesRealtime";
    readonly IFuturesRealtimeContext services = Typed(context);
    static readonly ActorTypeId TickRoute = new(ActorType.Realtime, FuturesTickTradeDataChangedEvent.Actor, FuturesTickTradeDataChangedEvent.Verb);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, IEvent>> _parseMap = new Dictionary<string, Func<IActorMessage, IEvent>>(StringComparer.Ordinal)
    {
        [FuturesTickTradeDataChangedEvent.Verb] = message => RestoreSource(message),
        [OpenPositionRoutesChangedEvent.Verb] = message => message.AsEvent<OpenPositionRoutesChangedEvent>()!
    }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<IFuturesRealtimeContext, IEvent, ValueTask>> _receiveMap = new Dictionary<Type, Func<IFuturesRealtimeContext, IEvent, ValueTask>>
    {
        [typeof(FuturesTickTradeDataChangedEvent)] = static (context, domainEvent) => ((FuturesTickTradeDataChangedEvent)domainEvent).ExecuteAsync(context),
        [typeof(OpenPositionRoutesChangedEvent)] = static (context, domainEvent) => ((OpenPositionRoutesChangedEvent)domainEvent).ExecuteAsync(context)
    }.ToFrozenDictionary();
    protected override async ValueTask OnApplicationStartup(IEventActorContext<FuturesRealtimeActor> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var routes = await services.DbFactory.TradeDb.GetOpenPositionRouteSnapshotAsync().ConfigureAwait(false);
        services.RouteIndex.ReplaceFromSnapshot(routes.Where(static value => value.Route.TradeType == TradeStrategyKind.FuturesOutright));
        await FuturesTickTradeDataChanged.RecoverAsync(services).ConfigureAwait(false);
        context.AddRealtimeRouter(TickRoute, Id);
    }

    protected override ValueTask OnShutdown(IEventActorContext<FuturesRealtimeActor> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.RemoveRealtimeRouter(TickRoute, Id);
        return ValueTask.CompletedTask;
    }

    protected override IEvent ParseMessage(IEventActorContext<FuturesRealtimeActor> context, IActorMessage message) => ParseMappedRealtimeEvent(context, message, _parseMap);
    protected override ValueTask ReceiveAsync(IEventActorContext<FuturesRealtimeActor> context, IEvent @event) => ResolveMappedEventHandler(@event, _receiveMap)(services, @event);
    protected override async ValueTask OnExceptionAsync(IEventActorContext<FuturesRealtimeActor> context, ActorThreadId threadId, IEvent @event, Exception ex) => await ex.SendErrorEventAsync<TomasAI.IFM.Shared.EventModelActor.Events.EventExceptionEvent, ActorEntityId>(ErrorType.EventService, context).ConfigureAwait(false);
    static FuturesTickTradeDataChangedEvent RestoreSource(IActorMessage message)
    {
        var source = message.AsEvent<FuturesTickTradeDataChangedEvent>()!;
        return MessageOrigins.Copy(source, source with
        {
            SourceDataset = string.IsNullOrEmpty(message.SourceDataset) ? source.SourceDataset : message.SourceDataset,
            SourceGenerationId = message.SourceGenerationId == Guid.Empty ? source.SourceGenerationId : message.SourceGenerationId
        });
    }
    static IFuturesRealtimeContext Typed(IRealtimeActorContext<FuturesRealtimeActor> context) => context as IFuturesRealtimeContext ?? throw new ArgumentException("Typed Futures realtime context required.", nameof(context));
}
