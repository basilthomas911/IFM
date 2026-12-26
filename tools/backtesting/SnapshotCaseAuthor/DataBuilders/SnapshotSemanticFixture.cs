using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using static SnapshotAdapterFixture;
internal static class SnapshotSemanticFixture
{
 internal static EsDailyStrategySnapshot[] Inputs()
 {
  using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.opening-group.json")));
  return document.RootElement.GetProperty("snapshots").EnumerateArray().Select(raw=>{
   var original=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(raw,EsDailySnapshotJson.CreateOptions())!;
   var ready=Input(original.Identity.StrategyCode);
   // Preserve independent original strategy facts and target windows, not policy-unit placeholders.
   ready=ready with{
    Market=P(ready.Market.Value! with{Bid=original.Market.Value!.Bid,Ask=original.Market.Value.Ask,LastTrade=original.Market.Value.LastTrade,BidSize=original.Market.Value.BidSize.Status==EsDailyFieldStatus.Present?original.Market.Value.BidSize:ready.Market.Value.BidSize,AskSize=original.Market.Value.AskSize.Status==EsDailyFieldStatus.Present?original.Market.Value.AskSize:ready.Market.Value.AskSize}),
    ObservationCut=P(original.ObservationCut.Value! with{ClockDomain=P("Original.UTC"),OriginalCreatedOnNs=original.ObservationCut.Value.OriginalCreatedOnNs.Status==EsDailyFieldStatus.Present?original.ObservationCut.Value.OriginalCreatedOnNs:N(At)}),
    InstrumentSession=P(ready.InstrumentSession.Value! with{Windows=original.InstrumentSession.Value!.Windows}) with{SourceReceipt=ready.InstrumentSession.SourceReceipt},
    MorningBull=original.MorningBull.Status==EsDailyFieldStatus.Present?P(original.MorningBull.Value! with{Protection=ready.MorningBull.Value?.Protection??new()}):original.MorningBull,
    MorningBear=original.MorningBear,AfternoonBullFade=original.AfternoonBullFade,AfternoonBearExtension=original.AfternoonBearExtension,
    DcIndicators=original.DcIndicators,Trigger=original.Trigger,PriorContext=original.PriorContext,SnapshotHash=null};
   var withRisk=SnapshotRiskFixture.ForSnapshot(ready);
   var captured=EsDailyCapturedRiskAuthorityCodec.Read(withRisk.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
   captured=captured with{Authority=captured.Authority with{AvailableCash=50_000m,RiskCapital=50_000m,PerTradeLossBudget=2_500m}};
   withRisk=withRisk with{Extensions=withRisk.Extensions.SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(captured)),SnapshotHash=null};
   return withRisk with{SnapshotHash=EsDailySnapshotWire.Hash(withRisk,Limits)};
  }).ToArray();
 }
}
