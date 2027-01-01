namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
/// <summary>Facts-only independent publications; absent patch fields do not erase another owner's facts.</summary>
public static class EsDailySnapshotMarketFactsMerge
{
 public static EsDailyField<EsDailyMarketFacts> Apply(EsDailyField<EsDailyMarketFacts> original,EsDailyField<EsDailyMarketFacts> incoming)
 {
  if(incoming.Status!=EsDailyFieldStatus.Present||incoming.Value is not {} value)return incoming;
  var before=original.Value??new();
  EsDailyField<T> Pick<T>(EsDailyField<T> field,EsDailyField<T> previous)where T:class=>field.Status==EsDailyFieldStatus.NotCaptured?previous:field;
  return incoming with{Value=before with{
   Bid=Pick(value.Bid,before.Bid),Ask=Pick(value.Ask,before.Ask),BidSize=Pick(value.BidSize,before.BidSize),AskSize=Pick(value.AskSize,before.AskSize),Spread=Pick(value.Spread,before.Spread),
   LastTrade=Pick(value.LastTrade,before.LastTrade),LastTradeSize=Pick(value.LastTradeSize,before.LastTradeSize),QuoteReceipt=Pick(value.QuoteReceipt,before.QuoteReceipt),TradeReceipt=Pick(value.TradeReceipt,before.TradeReceipt),
   FeedGeneration=Pick(value.FeedGeneration,before.FeedGeneration),FeedContinuous=Pick(value.FeedContinuous,before.FeedContinuous),FeedHealthy=Pick(value.FeedHealthy,before.FeedHealthy),FeedReceipt=Pick(value.FeedReceipt,before.FeedReceipt),
   CurrentIndicators=Pick(value.CurrentIndicators,before.CurrentIndicators),EconomicEvents=Pick(value.EconomicEvents,before.EconomicEvents),EventCoverageStartNs=Pick(value.EventCoverageStartNs,before.EventCoverageStartNs),EventCoverageEndNs=Pick(value.EventCoverageEndNs,before.EventCoverageEndNs),EventCoverageReceipt=Pick(value.EventCoverageReceipt,before.EventCoverageReceipt)}};
 }
}
