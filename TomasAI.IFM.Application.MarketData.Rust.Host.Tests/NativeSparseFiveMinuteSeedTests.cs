using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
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
 [Fact]public async Task Sparse_five_minute_VX_aggregates_original_trades_and_keeps_empty_intervals_absent()
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>new Reader(FiveMinuteTrades(call.Arg<HistoricalProviderRequest>())));
  var result=await FiveMinuteVx(provider).ReadAsync("VX20270217",TimeFrameType.FiveMinutes,default);
  Assert.Equal(48,result.Length);Assert.All(result,b=>{Assert.Equal(TimeSpan.FromMinutes(5),b.IntervalEndUtc-b.IntervalStartUtc);Assert.Equal(2,b.TradeCount);Assert.Equal(5,b.Volume);Assert.Equal(20,b.Open);Assert.Equal(22,b.Close);Assert.Equal(22,b.High);Assert.Equal(20,b.Low);Assert.Equal(b.IntervalStartUtc.AddSeconds(1),b.FirstMarketEventUtc);Assert.Equal(b.IntervalStartUtc.AddSeconds(241),b.LastMarketEventUtc);});
  Assert.All(result.Zip(result.Skip(1)),pair=>Assert.Equal(TimeSpan.FromMinutes(10),pair.Second.IntervalStartUtc-pair.First.IntervalStartUtc));
  Assert.All(provider.ReceivedCalls().Where(c=>c.GetMethodInfo().Name=="OpenRangeAsync"),c=>Assert.Equal(HistoricalDataSchema.Trades,((HistoricalProviderRequest)c.GetArguments()[0]!).Schema));
 }
 [Fact]public async Task Sparse_five_minute_unfinished_original_source_is_rejected()
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(call=>{var q=call.Arg<HistoricalProviderRequest>();return q.RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal)?new Reader(FiveMinuteTrades(q),complete:false):new Reader([]);});
  await Assert.ThrowsAsync<InvalidDataException>(()=>FiveMinuteVx(provider).ReadAsync("VX20270217",TimeFrameType.FiveMinutes,default));
 }
 [Fact]public async Task Sparse_five_minute_empty_history_stops_after_seven_days_without_fabricated_bars()
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(_=>new Reader([]));
  Assert.Empty(await FiveMinuteVx(provider).ReadAsync("VX20270217",TimeFrameType.FiveMinutes,default));
  Assert.Equal(7,provider.ReceivedCalls().Count(c=>c.GetMethodInfo().Name=="OpenRangeAsync"&&((HistoricalProviderRequest)c.GetArguments()[0]!).RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal)));
 }
 [Fact]public async Task Sparse_five_minute_paid_history_is_not_opened()
 {
  var provider=Provider(0.01m);await Assert.ThrowsAsync<InvalidOperationException>(()=>FiveMinuteVx(provider).ReadAsync("VX20270217",TimeFrameType.FiveMinutes,default));await provider.DidNotReceive().OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>());
 }
 [Fact]public async Task Sparse_five_minute_estimated_record_budget_rejects_before_opening_sparse_range()
 {
  var provider=Provider(0m);provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns(_=>new Reader([]));provider.EstimateAsync(Arg.Any<HistoricalProviderRequest>(),Arg.Any<CancellationToken>()).Returns(call=>new HistoricalProviderEstimate(EstimatedCostUsd:0m,EstimatedBytes:0,EstimatedRecords:call.Arg<HistoricalProviderRequest>().RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal)?250001:0,EstimatedAtUtc:Now));
  await Assert.ThrowsAsync<InvalidOperationException>(()=>FiveMinuteVx(provider).ReadAsync("VX20270217",TimeFrameType.FiveMinutes,default));Assert.DoesNotContain(provider.ReceivedCalls(),c=>c.GetMethodInfo().Name=="OpenRangeAsync"&&((HistoricalProviderRequest)c.GetArguments()[0]!).RequestHash.StartsWith("sparse-vx-seed-v1",StringComparison.Ordinal));
 }
 static HistoricalProviderRecord[] FiveMinuteTrades(HistoricalProviderRequest request)
 {
  var anchor=new DateTimeOffset(2026,11,17,0,0,0,TimeSpan.Zero);var trades=Enumerable.Range(0,48).SelectMany(i=>new[]{new HistoricalProviderRecord{Kind=HistoricalProviderRecordKind.Trade,Symbol="VX/G7",InstrumentId="42",PublisherId="105",EventTimestampUtc=anchor.AddMinutes(i*10).AddSeconds(1),CloseOrPrice=20,VolumeOrSize=2,SourceSequence=i*2+1},new HistoricalProviderRecord{Kind=HistoricalProviderRecordKind.Trade,Symbol="VX/G7",InstrumentId="42",PublisherId="105",EventTimestampUtc=anchor.AddMinutes(i*10).AddSeconds(241),CloseOrPrice=22,VolumeOrSize=3,SourceSequence=i*2+2}}).ToArray();
  return trades.Concat(new[]{trades[0],trades[0] with{EventTimestampUtc=anchor.AddMinutes(5).AddSeconds(1),SourceSequence=999,Action=NormalizedTradeAction.Cancel}}).Where(t=>t.EventTimestampUtc>=request.StartUtc&&t.EventTimestampUtc<request.EndUtc).ToArray();
 }
 static NativeFuturesSeedReplay FiveMinuteVx(IMarketDataHistoricalProvider provider)
 {
  var replay=Substitute.For<INativeSeedReplaySource>();replay.Open(Arg.Any<DatabentoContractRegistration>(),Arg.Any<DateTimeOffset>(),Arg.Any<TimeSpan>(),Arg.Any<CancellationToken>()).Returns(_=>new Reader([]));
  return new(replay,new(){FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3") with{DataSource=FeedDataSourceMode.DatabentoLive},Contracts=[new(){DomainContractId="VX20270217",ProviderContractName="VX/G7",AssetTypeId=AssetTypeId.Futures,Dataset="XCBF.PITCH"}]},new CmeFuturesMarketSessionCalendar(),new Clock(new(2026,11,17,23,30,0,TimeSpan.Zero)),historical:provider);
 }
}
