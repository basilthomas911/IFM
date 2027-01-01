using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.Interop;
using Xunit;

public sealed class LiveTradeReplaySubscriptionTests
{
 const long Start=1_798_647_763_666_657_300;
 [Fact]public void Cold_capture_pairs_requested_start_with_one_replay_capable_trade_lane()
 {
  var source=LiveTradeReplaySubscription.ColdCapture("ESH7",Start);
  RequireCommon(source);Assert.Equal(MarketDataKinds.Trade|MarketDataKinds.SessionVolume,source.Subscription.DataKinds);
 }
 [Fact]public void Live_observation_pairs_exact_boundary_start_with_quotes_and_same_trade_lane()
 {
  var source=LiveTradeReplaySubscription.LiveObservation("ESH7",Start);
  RequireCommon(source);Assert.Equal(MarketDataKinds.Quote|MarketDataKinds.Trade|MarketDataKinds.SessionVolume,source.Subscription.DataKinds);
 }
 [Fact]public void Both_requests_keep_original_start_and_symbol_without_enabling_other_replays()
 {
  var cold=LiveTradeReplaySubscription.ColdCapture("ESH7",Start);var live=LiveTradeReplaySubscription.LiveObservation("ESH7",Start);
  Assert.Equal(cold.Options.TradeReplayStartTimestampNanoseconds,live.Options.TradeReplayStartTimestampNanoseconds);
  Assert.Equal(cold.Subscription with{DataKinds=cold.Subscription.DataKinds|MarketDataKinds.Quote},live.Subscription);
  Assert.Equal(0UL,cold.Options.StatisticsReplayStartTimestampNanoseconds);Assert.Equal(0UL,live.Options.StatisticsReplayStartTimestampNanoseconds);
 }
 [Theory][InlineData(0)][InlineData(-1)]public void Missing_or_invalid_start_cannot_become_a_live_only_request(long start)
 {
  Assert.Throws<InvalidDataException>(()=>LiveTradeReplaySubscription.ColdCapture("ESH7",start));
  Assert.Throws<InvalidDataException>(()=>LiveTradeReplaySubscription.LiveObservation("ESH7",start));
 }
 [Theory][InlineData("")][InlineData(" ")]public void Explicit_symbol_required(string symbol)
 {
  Assert.Throws<InvalidDataException>(()=>LiveTradeReplaySubscription.ColdCapture(symbol,Start));
  Assert.Throws<InvalidDataException>(()=>LiveTradeReplaySubscription.LiveObservation(symbol,Start));
 }
 static void RequireCommon(LiveTradeReplaySubscription source)
 {
  Assert.Equal(checked((ulong)Start),source.Options.TradeReplayStartTimestampNanoseconds);
  Assert.Equal("GLBX.MDP3",source.Options.Dataset);Assert.Equal(FeedDataSourceMode.DatabentoLive,source.Options.DataSource);
  Assert.Equal("ESH7",source.Subscription.Symbol);Assert.Equal(DatabentoInputSymbology.RawSymbol,source.Subscription.InputSymbology);
  Assert.True(source.Subscription.DataKinds.HasFlag(MarketDataKinds.Trade));Assert.True(source.Subscription.DataKinds.HasFlag(MarketDataKinds.SessionVolume));
  Assert.Equal(MarketDataKinds.None,source.Subscription.DataKinds&(MarketDataKinds.Statistics|MarketDataKinds.MboOrderUpdate));
 }
}
