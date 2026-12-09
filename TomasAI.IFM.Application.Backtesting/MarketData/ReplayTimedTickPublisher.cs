using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Observes the actual joined replay publisher without changing its
/// durable batch/recovery selection, context, event or borrowed lease ownership.
/// Unsupported custom publishers are left untouched, never given capabilities.</summary>
public sealed class ReplayTimedTickPublisher : IReplayTickAggregationEventPublisher,
    IDurableTickPublicationBatch, IRecoveredFuturesItiPublisher, ITickAggregationPublisherDiagnostics
{
    readonly IReplayTickAggregationEventPublisher inner;
    readonly IDurableTickPublicationBatch batches;
    readonly IRecoveredFuturesItiPublisher recovered;
    readonly ITickAggregationPublisherDiagnostics diagnostics;
    readonly ReplayStageTimings timings;
    ReplayTimedTickPublisher(IReplayTickAggregationEventPublisher inner, IDurableTickPublicationBatch batches,
        IRecoveredFuturesItiPublisher recovered, ITickAggregationPublisherDiagnostics diagnostics, ReplayStageTimings timings)
        => (this.inner, this.batches, this.recovered, this.diagnostics, this.timings) = (inner,batches,recovered,diagnostics,timings);
    public static ITickAggregationEventPublisher Wrap(ITickAggregationEventPublisher publisher, ReplayStageTimings? timings)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        return timings is not null && publisher is IReplayTickAggregationEventPublisher replay
            && publisher is IDurableTickPublicationBatch batch && publisher is IRecoveredFuturesItiPublisher recovery
            && publisher is ITickAggregationPublisherDiagnostics diagnostic
            ? new ReplayTimedTickPublisher(replay,batch,recovery,diagnostic,timings) : publisher;
    }
    public bool IsRunning => inner.IsRunning;
    public bool JoinsSourceFrame => inner.JoinsSourceFrame;
    public TimeProvider BusinessClock => inner.BusinessClock;
    public RealtimeTickPublisherSnapshot GetSnapshot() => diagnostics.GetSnapshot();
    public ValueTask StartAsync() => inner.StartAsync();
    public ValueTask StartAsync(CancellationToken cancellationToken) => inner.StartAsync(cancellationToken);
    public ValueTask StopAsync() => inner.StopAsync();
    public ValueTask StopAsync(CancellationToken cancellationToken) => inner.StopAsync(cancellationToken);
    public ValueTask DisposeAsync() => inner.DisposeAsync();
    public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent value) => inner.PublishAsync(value);
    public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent value,CancellationToken cancellationToken) => inner.PublishAsync(value,cancellationToken);
    public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent value) => inner.PublishAsync(value);
    public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent value,CancellationToken cancellationToken) => inner.PublishAsync(value,cancellationToken);
    public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent value) => inner.PublishAsync(value);
    public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent value,CancellationToken cancellationToken) => inner.PublishAsync(value,cancellationToken);
    public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent value) => inner.PublishAsync(value);
    public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent value,CancellationToken cancellationToken) => inner.PublishAsync(value,cancellationToken);
    public ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent value,ITickQuoteBufferLease lease) => PublishAsync(value,lease,CancellationToken.None);
    public async ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent value,ITickQuoteBufferLease lease,CancellationToken cancellationToken)
    {
        using var timing = timings.Begin(ReplayStage.QuotePublication,value.QuoteCount);
        await inner.PublishAsync(value,lease,cancellationToken).ConfigureAwait(false);
        timing.Succeed();
    }
    public ValueTask PublishBatchAsync(IReadOnlyList<IEvent> sources,bool recovered,CancellationToken token) => batches.PublishBatchAsync(sources,recovered,token);
    public ValueTask PublishRecoveredAsync(FuturesMarketPriceUpdatedRealtimeEvent source,CancellationToken token) => recovered.PublishRecoveredAsync(source,token);
    public ValueTask PublishRecoveredAsync(FuturesTradeReplayBatchRealtimeEvent source,CancellationToken token) => recovered.PublishRecoveredAsync(source,token);
}
