using System.Diagnostics;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Host.Seeding;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using Xunit;
using Xunit.Abstractions;

namespace TomasAI.IFM.Application.MarketData.Rust.Host.Tests;

public sealed partial class NativeIndicatorSeedTests
{
 [Theory][InlineData(TimeFrameType.FifteenMinutes)][InlineData(TimeFrameType.OneHour)]
 public async Task Required_sparse_intraday_frames_use_exact_duration_and_original_traded_intervals(TimeFrameType frame)
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>new Reader(IntradayTrades(call.Arg<HistoricalProviderRequest>(),frame)));
  var bars=await FiveMinuteVx(provider).ReadAsync("VX20270217",frame,default);Assert.Equal(48,bars.Length);var duration=frame==TimeFrameType.OneHour?TimeSpan.FromHours(1):TimeSpan.FromMinutes(15);
  Assert.All(bars,b=>{Assert.Equal(frame,b.TimeFrame);Assert.Equal(duration,b.IntervalEndUtc-b.IntervalStartUtc);Assert.Equal(2,b.TradeCount);Assert.Equal(5,b.Volume);Assert.Equal(20,b.Open);Assert.Equal(22,b.Close);Assert.Equal(b.IntervalStartUtc.AddSeconds(1),b.FirstMarketEventUtc);Assert.Equal(b.IntervalEndUtc.AddSeconds(-1),b.LastMarketEventUtc);});
  Assert.All(bars.Zip(bars.Skip(1)),pair=>Assert.True(pair.Second.IntervalStartUtc>pair.First.IntervalEndUtc));
 }
 [Fact]public async Task Required_four_hours_retains_qualified_dense_original_trade_path_without_sparse_day_extension()
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>new Reader(IntradayTrades(call.Arg<HistoricalProviderRequest>(),TimeFrameType.FourHours,sparse:false)));
  var bars=await FiveMinuteVx(provider).ReadAsync("VX20270217",TimeFrameType.FourHours,default);Assert.Equal(48,bars.Length);Assert.All(bars,b=>Assert.True(b.IsComplete&&b.IsValid));Assert.DoesNotContain(provider.ReceivedCalls(),c=>c.GetMethodInfo().Name=="OpenRangeAsync"&&((HistoricalProviderRequest)c.GetArguments()[0]!).RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal));
 }
 [Theory][InlineData(TimeFrameType.FifteenMinutes)][InlineData(TimeFrameType.OneHour)]
 public async Task Wider_sparse_frames_reject_unfinished_original_source(TimeFrameType frame)
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>{var q=call.Arg<HistoricalProviderRequest>();return q.RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal)?new Reader(IntradayTrades(q,frame),complete:false):new Reader([]);});await Assert.ThrowsAsync<InvalidDataException>(()=>FiveMinuteVx(provider).ReadAsync("VX20270217",frame,default));
 }
 [Theory][InlineData(TimeFrameType.FifteenMinutes)][InlineData(TimeFrameType.OneHour)]
 public async Task Wider_sparse_frames_retain_seven_day_empty_history_bound(TimeFrameType frame)
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(_=>new Reader([]));Assert.Empty(await FiveMinuteVx(provider).ReadAsync("VX20270217",frame,default));Assert.Equal(7,provider.ReceivedCalls().Count(c=>c.GetMethodInfo().Name=="OpenRangeAsync"&&((HistoricalProviderRequest)c.GetArguments()[0]!).RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal)));
 }
 [Theory][InlineData(TimeFrameType.FifteenMinutes)][InlineData(TimeFrameType.OneHour)]
 public async Task Wider_sparse_frames_retain_zero_dollar_limit(TimeFrameType frame)
 {var provider=Provider(0.01m);await Assert.ThrowsAsync<InvalidOperationException>(()=>FiveMinuteVx(provider).ReadAsync("VX20270217",frame,default));await provider.DidNotReceive().OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>());}
 [Theory][InlineData(TimeFrameType.FifteenMinutes)][InlineData(TimeFrameType.OneHour)]
 public async Task Wider_sparse_frames_retain_original_record_budget(TimeFrameType frame)
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(_=>new Reader([]));provider.EstimateAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<CancellationToken>()).Returns(call=>new HistoricalProviderEstimate(0,0,call.Arg<HistoricalProviderRequest>().RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal)?250001:0,Now));await Assert.ThrowsAsync<InvalidOperationException>(()=>FiveMinuteVx(provider).ReadAsync("VX20270217",frame,default));Assert.DoesNotContain(provider.ReceivedCalls(),c=>c.GetMethodInfo().Name=="OpenRangeAsync"&&((HistoricalProviderRequest)c.GetArguments()[0]!).RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal));
 }
 static HistoricalProviderRecord[] IntradayTrades(HistoricalProviderRequest request,TimeFrameType frame,bool sparse=true)
 {
  var windows=RsiHistoricalSeedWindowModel.Create(frame,sparse?96:48,new DateTimeOffset(2026,11,17,23,0,0,TimeSpan.Zero),new CmeFuturesMarketSessionCalendar());
  return windows.Where((_,index)=>!sparse||index%2==1).SelectMany((w,i)=>new[]{new HistoricalProviderRecord{Kind=HistoricalProviderRecordKind.Trade,Symbol="VX/G7",InstrumentId="42",PublisherId="105",EventTimestampUtc=w.StartUtc.AddSeconds(1),CloseOrPrice=20,VolumeOrSize=2,SourceSequence=i*2+1},new HistoricalProviderRecord{Kind=HistoricalProviderRecordKind.Trade,Symbol="VX/G7",InstrumentId="42",PublisherId="105",EventTimestampUtc=w.EndUtc.AddSeconds(-1),CloseOrPrice=22,VolumeOrSize=3,SourceSequence=i*2+2}}).Where(t=>t.EventTimestampUtc>=request.StartUtc&&t.EventTimestampUtc<request.EndUtc).ToArray();
 }
}
