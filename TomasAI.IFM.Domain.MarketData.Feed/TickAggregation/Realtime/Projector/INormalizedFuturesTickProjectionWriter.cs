using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
namespace TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Projector;

/// <summary>Infrastructure-only persistence of the original normalized source rows. A successful task
/// means the selected owning store committed the complete observation; it is never a strategy decision.</summary>
public interface INormalizedFuturesTickProjectionWriter
{
 Task WriteTradeAsync(FuturesTickTradeDataInsertedEvent source,CancellationToken token);
 Task WriteQuoteAsync(FuturesTickQuoteDataInsertedEvent source,CancellationToken token);
}
