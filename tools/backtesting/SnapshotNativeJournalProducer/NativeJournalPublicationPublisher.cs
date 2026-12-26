using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
namespace Ifm.SnapshotNativeJournalProducer;
/// <summary>Explicit journal-only profile decorator over a REAL owning publisher. Every normal event
/// and quote lease is forwarded unchanged. It may not be composed alongside the ordinary ITI realtime
/// actor, which would independently consume the same source.</summary>
public sealed class NativeJournalPublicationPublisher:ITickAggregationEventPublisher
{
 readonly ITickAggregationEventPublisher actual;readonly NativeJournalOriginalCommandProducer source;
 public NativeJournalPublicationPublisher(ITickAggregationEventPublisher actual,NativeJournalOriginalCommandProducer source,IActorRegistry exactActivatedRegistry)
 {
  if(exactActivatedRegistry.ActorTypes.Any(t=>t==typeof(IActor<FuturesItiSignalRealtimeActor>)))throw new InvalidDataException("NATIVE.PRODUCER.DUPLICATE_ORDERED_CONSUMER_FORBIDDEN");
  this.actual=actual;this.source=source;
 }
 public bool IsRunning=>actual.IsRunning;
 public ValueTask StartAsync()=>actual.StartAsync();public ValueTask StartAsync(CancellationToken t)=>actual.StartAsync(t);
 public ValueTask StopAsync()=>actual.StopAsync();public ValueTask StopAsync(CancellationToken t)=>actual.StopAsync(t);
 public ValueTask DisposeAsync()=>actual.DisposeAsync();
 public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent e)=>PublishAsync(e,CancellationToken.None);
 public async ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent e,CancellationToken t)
 {await actual.PublishAsync(e,t).ConfigureAwait(false);await source.ConsumeOriginalPublicationAsync(e,t).ConfigureAwait(false);}
 public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent e)=>actual.PublishAsync(e);
 public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent e,CancellationToken t)=>actual.PublishAsync(e,t);
 public ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent e,ITickQuoteBufferLease lease)=>actual.PublishAsync(e,lease);
 public ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent e,ITickQuoteBufferLease lease,CancellationToken t)=>actual.PublishAsync(e,lease,t);
 public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent e)=>actual.PublishAsync(e);
 public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent e,CancellationToken t)=>actual.PublishAsync(e,t);
 public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent e)=>actual.PublishAsync(e);
 public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent e,CancellationToken t)=>actual.PublishAsync(e,t);
}
