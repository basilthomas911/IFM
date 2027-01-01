using System.Runtime.CompilerServices;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Definitions;
using Xunit;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed class LivePreparationKernelTests
{
 static readonly DateTimeOffset Now=new(2026,12,31,14,31,0,TimeSpan.Zero);
 static long Ns(DateTimeOffset value)=>(value.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>Now;}
 static LiveCurrentInstrumentReference Reference()=>new("ES20270319","ESH7",1,42,new(2026,12,31),Ns(Now.AddSeconds(-1)),"UnitTestOnly","UnitOnly");
 [Fact] public async Task Concrete_provider_uses_normal_kernels_and_explicit_bootstrap_origin()
 {
  var start=Now.AddHours(-24);var p=new NativeReplayLiveCurrentFactsCapture(Reference(),new CmeFuturesMarketSessionCalendar(),new Clock(),Ns(start),ct=>Trades(start,ct));var r=await p.ReadAsync("ES20270319",new(2026,12,31),default);
  Assert.True(p.TradeSourceReplayRequested);Assert.NotEmpty(r.Prefix);Assert.NotEmpty(r.Cohorts);Assert.NotNull(r.Bootstrap);Assert.NotEqual(r.OriginalEpoch,r.Bootstrap!.OriginalSdkEpoch);Assert.Equal(r.Prefix[0].EventNs,r.Bootstrap.NativeOwnerStartNs);
  Assert.True(r.Prefix[0].VerifiedEpochStart);Assert.All(r.Prefix.Skip(1),x=>Assert.False(x.VerifiedEpochStart));Assert.All(r.Prefix,x=>Assert.True(x.CohortIndex>=0));Assert.All(r.Ema,x=>Assert.StartsWith(NativeReplayLiveCurrentFactsCapture.BootstrapModel,x.Signal.Metadata.CalculationVersion));
  Assert.True(r.Ema[^1].Signal.IsWarm);Assert.True(r.Atr[^1].Signal.IsWarm);Assert.Equal(14,r.Atr[^1].Signal.PeriodLength);Assert.True(r.LatestInputs.Atr.IsUsableAt("ES20270319",Now.UtcDateTime));Assert.Equal(new DateOnly(2026,12,31),r.LatestInputs.AtrValueDate);
  var memory=new EsDailyFactOnlyNativeMemory();var intake=new EsDailyFactOnlyNativeIntake(memory,new CmeFuturesMarketSessionCalendar(),new Clock(),typedRuntime:true);
  foreach(var row in r.Prefix){var command=LivePreparedSession.CreatePrefixCommand("ES20270319",new(2026,12,31),1,42,r.OriginalEpoch,row,r.Cohorts);Assert.True(command.DailyAtr!.IsUsableAt("ES20270319",command.Timestamp));await intake.ConsumeAsync([command],default);}
  Assert.Equal(0,intake.SourceFailures);Assert.True(memory.TryRead(r.OriginalEpoch,r.Prefix[^1].Ordinal,out var actual));Assert.NotNull(actual);Assert.True(actual!.OriginalPrefixComplete);
 }
 [Fact] public async Task Insufficient_source_history_is_not_ready()
 {var start=Now.AddHours(-24);var p=new NativeReplayLiveCurrentFactsCapture(Reference(),new CmeFuturesMarketSessionCalendar(),new Clock(),Ns(start),ct=>Trades(Now.AddHours(-1),ct));var error=await Assert.ThrowsAsync<InvalidDataException>(()=>p.ReadAsync("ES20270319",new(2026,12,31),default));Assert.Contains("BOOTSTRAP_WARM_COHORT_UNAVAILABLE",error.Message);}
 [Fact] public async Task Foreign_instrument_is_rejected_before_any_prefix_is_exported(){var start=Now.AddHours(-24);var p=new NativeReplayLiveCurrentFactsCapture(Reference() with{InstrumentId=99},new CmeFuturesMarketSessionCalendar(),new Clock(),Ns(start),ct=>Trades(start,ct));await Assert.ThrowsAsync<InvalidDataException>(()=>p.ReadAsync("ES20270319",new(2026,12,31),default));}
 [Fact] public async Task Missing_original_source_ordinal_is_rejected(){var start=Now.AddHours(-24);var p=new NativeReplayLiveCurrentFactsCapture(Reference(),new CmeFuturesMarketSessionCalendar(),new Clock(),Ns(start),ct=>GapTrades(start,ct));await Assert.ThrowsAsync<InvalidDataException>(()=>p.ReadAsync("ES20270319",new(2026,12,31),default));}
 static async IAsyncEnumerable<LiveBootstrapTrade> GapTrades(DateTimeOffset start,[EnumeratorCancellation]CancellationToken token){await foreach(var row in Trades(start,token))if(row.Source.Price.Trade!.Value.TradeOrdinal!=5)yield return row;}
 static async IAsyncEnumerable<LiveBootstrapTrade> Trades(DateTimeOffset start,[EnumeratorCancellation]CancellationToken token)
 {
  var epoch=Guid.NewGuid();long ordinal=0;var calendar=new CmeFuturesMarketSessionCalendar();
  for(var at=start;at<=Now;at=at.AddMinutes(1)){
   token.ThrowIfCancellationRequested();var date=calendar.GetValueDate(at);if(!calendar.IsTradingDate(date))continue;var session=calendar.GetSession(date);if(at<session.StartUtc||at>=session.EndUtc)continue;
   var price=7400m+(ordinal%11);var source=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),EntityId=new("ES20270319",date,AssetTypeId.Futures),SourceDataset="GLBX.MDP3",SourceGenerationId=epoch,EventSource="UnitTestOnly",ReceivedOn=at.UtcDateTime,UpdateSource=FuturesMarketPriceUpdateSource.Trade,Price=new("ES20270319",42,1,AssetTypeId.Futures,date,null,new(price,2,++ordinal,at,at,NormalizedTradeAction.New,StreamEpochId:epoch,TradeOrdinal:ordinal))};yield return new(source,Ns(at),Ns(at));
  }await Task.CompletedTask;
 }
}
