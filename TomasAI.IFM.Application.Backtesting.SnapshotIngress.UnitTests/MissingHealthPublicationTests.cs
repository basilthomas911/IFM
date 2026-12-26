using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
public sealed class MissingHealthPublicationTests
{
 const string Contract="ES20261218";static readonly DateOnly Day=new(2026,11,4);
 static EsDailySnapshotCaptureTrigger Trigger(long cut)=>new("MissingHealthComponent","ES.Daily",Guid.NewGuid(),KnowledgeCutNs:cut,EventNs:cut,SignalCreatedNs:cut,InstrumentFacts:P(new EsDailyInstrumentSession{Contract=P(Contract),ValueDate=P("2026-11-04")}));
 static EsDailyMarketFacts Read(EsDailySnapshotMarketMemory memory,long cut)=>memory.Read(Trigger(cut),Contract,Day,cut)!.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;
 [Fact]public void Existing_required_explicit_health_constructor_keeps_its_semantics()
 {
  var source=MarketSourcePublicationTests.Price(At,6000);Assert.True(source.HealthObserved);var m=new EsDailySnapshotMarketMemory(8);m.Observe(source);Assert.True(Read(m,At).FeedHealthy.Value!.Value);
 }
 [Theory][InlineData(false)][InlineData(true)]public void Absent_health_is_not_interpreted_from_placeholder_boolean(bool placeholder)
 {
  var source=MarketSourcePublicationTests.Price(At,6000);source=source with{Health=source.Health with{Running=placeholder,Healthy=placeholder},HealthObserved=false,SourceVersion="NativeReplayAcceptedPublication.v1"};
  var m=new EsDailySnapshotMarketMemory(8);m.Observe(source);var facts=Read(m,At);
  Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,facts.FeedHealthy.Status);Assert.Null(facts.FeedHealthy.Value);Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,facts.FeedReceipt.Status);
  Assert.Equal("5999.75",facts.Bid.Value!.ExactText);Assert.Equal("6000",facts.LastTrade.Value!.ExactText);Assert.Equal(source.OriginalPayloadSha256,facts.QuoteReceipt.Value!.PayloadSha256.Value);
  Assert.Equal("NativeReplayAcceptedPublication.v1",facts.QuoteReceipt.Value.SourceVersion.Value);
 }
 [Theory][InlineData(false)][InlineData(true)]public void Quote_only_publication_reuses_only_actual_same_generation_health_with_original_receipt(bool healthy)
 {
  var initial=MarketSourcePublicationTests.Price(At,6000);initial=initial with{CurrentPrice=null,Health=initial.Health with{Healthy=healthy}};
  var m=new EsDailySnapshotMarketMemory(8);m.Observe(initial);m.Observe(MarketSourcePublicationTests.Price(At+10000,6001)with{HealthObserved=false});
  var facts=Read(m,At+10000);Assert.Equal(healthy,facts.FeedHealthy.Value!.Value);Assert.Equal(At.ToString(),facts.FeedReceipt.Value!.AvailableNs.Value!.ExactText);Assert.Equal("6000.75",facts.Bid.Value!.ExactText);
 }
 [Fact]public void Prior_generation_health_never_fills_new_generation_quote_source()
 {
  var m=new EsDailySnapshotMarketMemory(8);m.Observe(MarketSourcePublicationTests.Price(At,6000));m.Observe(MarketSourcePublicationTests.Price(At+10000,6001,"new-generation")with{HealthObserved=false});
  var facts=Read(m,At+10000);Assert.Equal("new-generation",facts.FeedGeneration.Value);Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,facts.FeedHealthy.Status);Assert.Equal("6000.75",facts.Bid.Value!.ExactText);
 }
 [Fact]public void Later_health_receipt_cannot_repair_an_earlier_capture_cut()
 {
  var m=new EsDailySnapshotMarketMemory(8);m.Observe(MarketSourcePublicationTests.Price(At,6000)with{HealthObserved=false});m.Observe(MarketSourcePublicationTests.Price(At+10000,6001)with{CurrentPrice=null});
  Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,Read(m,At).FeedHealthy.Status);Assert.True(Read(m,At+10000).FeedHealthy.Value!.Value);
 }
 [Fact]public void Missing_health_does_not_gate_four_target_snapshot_creation()
 {
  var m=new EsDailySnapshotMarketMemory(8);m.Observe(MarketSourcePublicationTests.Price(At,6000)with{HealthObserved=false});var trigger=Trigger(At);
  var snapshots=EsDailySnapshotCapture.Capture(trigger,null,Limits,[m.Read(trigger,Contract,Day,At)!]);Assert.Equal(4,snapshots.Length);
  Assert.All(snapshots,s=>{Assert.Equal("6000",s.Market.Value!.LastTrade.Value!.ExactText);Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,s.Market.Value.FeedHealthy.Status);});
 }
 [Fact]public void Actual_market_operator_distinguishes_missing_health_from_observed_unhealthy()
 {
  var m=new EsDailySnapshotMarketMemory(8);m.Observe(MarketSourcePublicationTests.Price(At,6000)with{HealthObserved=false});var fields=Read(m,At);var baseline=Input();
  var missing=baseline with{Market=P(baseline.Market.Value! with{FeedHealthy=fields.FeedHealthy,FeedReceipt=fields.FeedReceipt})};var policy=new EsDailySnapshotMarketPolicy();
  var absent=policy.Assess(missing);Assert.Equal(EsDailyBusinessDecision.InputUnavailable,absent.Decision);Assert.Equal("MC.INPUT_UNAVAILABLE",absent.ReasonCode);
  var observed=policy.Assess(baseline with{Market=P(baseline.Market.Value! with{FeedHealthy=P(new EsDailyFlag(false))})});Assert.Equal(EsDailyBusinessDecision.NotEligible,observed.Decision);Assert.Equal("MC.FEED_UNHEALTHY",observed.ReasonCode);
 }
}
