using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public partial class PolicyProjectionTests
{
 [Fact]public void ModeledQuoteGenerationBindsDeclaredFeedWithoutLiveIdentity(){var model=new ResearchMissingMarketModel(ResearchMissingMarketModel.Version,new string('c',64),1,10,true,true,true);var actual=ResearchModeledSnapshotFacts.Market(model,Run(),Start,1,6000,new(),new());foreach(var target in actual.Targets.Values){var market=target.Market!.Value!;var quote=market.QuoteReceipt.Value!;Assert.Equal(market.FeedGeneration.Value,quote.SourceEpoch.Value);Assert.Equal(ResearchMissingMarketModel.Version,quote.SourceEpoch.Value);Assert.Equal(EsDailyFieldStatus.NotCaptured,quote.EventId.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,quote.LogId.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,market.LastTrade.Status);}}
}
