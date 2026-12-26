using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public partial class PolicyProjectionTests
{
 [Fact]public void SyntheticQuotePatchCannotReplaceOriginalTradeValueKindOrReceipt(){var policy=Run();var originalReceipt=new EsDailySourceReceipt{SourceId=EsDailyField<string>.Present("ActualRaw12"),SourceVersion=EsDailyField<string>.Present("PinnedRawRow.v1")};var trade=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"points","ActualRaw12",BitsHex:BitConverter.DoubleToUInt64Bits(6000).ToString("x16")),originalReceipt);var original=EsDailyField<EsDailyMarketFacts>.Present(new(){LastTrade=trade,TradeReceipt=EsDailyField<EsDailySourceReceipt>.Present(originalReceipt)});var patch=ResearchModeledSnapshotFacts.Market(new(ResearchMissingMarketModel.Version,new string('c',64),1,10,true,true,true),policy,Start,1,6000,new(),new());foreach(var target in patch.Targets.Values){Assert.Equal(EsDailyFieldStatus.NotCaptured,target.Market!.Value!.LastTrade.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,target.Market.Value.TradeReceipt.Status);var merged=EsDailySnapshotMarketFactsMerge.Apply(original,target.Market);Assert.Same(trade,merged.Value!.LastTrade);Assert.Same(originalReceipt,merged.Value.TradeReceipt.Value);Assert.Equal(EsDailyNumericType.Float64,merged.Value.LastTrade.Value!.NumericType);}}
}


