using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using IFM.Qualification.EsDailyLiveSource;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Definitions;
using Xunit;

public sealed class LiveBootstrapHolidayCarryTests
{
 static readonly DateTimeOffset Now=new(2027,1,4,14,31,0,TimeSpan.Zero);
 static readonly DateTimeOffset ReplayStart=new(2027,1,3,15,30,0,TimeSpan.Zero);
 static readonly DateTimeOffset PriorClose=new(2026,12,31,22,0,0,TimeSpan.Zero);
 static long Ns(DateTimeOffset time)=>(time.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>Now;}
 static CmeFuturesMarketSessionCalendar Calendar()=>new([new DateOnly(2027,1,1)]);
 static LiveCurrentInstrumentReference Current=>new("ES20270319","ESH7",1,42,new(2027,1,4),Ns(Now),"UnitOnly.CurrentReference","UnitOnly.Definition");
 static ImmutableArray<FuturesTradeSessionBarReadModel> Bars(){var b=ImmutableArray.CreateBuilder<FuturesTradeSessionBarReadModel>();for(var at=PriorClose.AddHours(-4);at<PriorClose;at=at.AddMinutes(5))b.Add(new(){ContractId=Current.Contract,ValueDate=new(2026,12,31),TimeFrame=TimeFrameType.FiveMinutes,ObservationId=new(Guid.NewGuid()),IntervalStartUtc=at,IntervalEndUtc=at.AddMinutes(5),CalculatedAtUtc=at.AddMinutes(5),FirstMarketEventUtc=at,LastMarketEventUtc=at.AddMinutes(4),Open=7400,High=7401,Low=7399,Close=7400,IsComplete=true,IsValid=true,LastSourceSequence=Ns(at)});return b.ToImmutable();}
 [Fact] public async Task Authentic_prior_session_facts_warm_Monday_before_RTH_without_inventing_closed_market_bars()
 {
  var c=Calendar();var unseeded=new NativeReplayLiveCurrentFactsCapture(Current,c,new Clock(),Ns(ReplayStart),Trades);
  var missing=await Assert.ThrowsAsync<InvalidDataException>(()=>unseeded.ReadAsync(Current.Contract,Current.SessionDate,default));Assert.Contains("WARM_COHORT_UNAVAILABLE",missing.Message);
  var seeded=new NativeReplayLiveCurrentFactsCapture(Current,c,new Clock(),Ns(ReplayStart),Trades,new(Bars(),"UnitOnly.HistoricalCarry"));
  var result=await seeded.ReadAsync(Current.Contract,Current.SessionDate,default);
  Assert.True(result.Prefix[0].EventNs<=Ns(new(2027,1,4,14,30,0,TimeSpan.Zero)));
  Assert.All(result.Prefix,x=>Assert.True(x.EventNs>=Ns(c.GetSession(Current.SessionDate).StartUtc)));
  Assert.All(result.Ema,x=>Assert.Equal(Current.SessionDate,x.Observation.ValueDate));
  Assert.True(result.LatestInputs.Atr.IsUsableAt(Current.Contract,Now.UtcDateTime));Assert.Contains("UnitOnly.HistoricalCarry",result.Bootstrap!.Scope);
 }
 [Fact] public void Closed_gap_requires_complete_prior_close_and_explicit_holiday_and_no_skipped_open_session()
 {
  var b=Bars();var c=Calendar();LiveBootstrapBarSeed.Validate(b,Current.Contract,Ns(ReplayStart),c);
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b,Current.Contract,Ns(ReplayStart),new CmeFuturesMarketSessionCalendar()));
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.RemoveAt(b.Length-1),Current.Contract,Ns(ReplayStart),c));
  Assert.False(LiveBootstrapBarSeed.IsScheduledClosedSpan(PriorClose,new(2027,1,4,23,0,0,TimeSpan.Zero),c));
  Assert.False(LiveBootstrapBarSeed.IsScheduledClosedSpan(PriorClose.AddMinutes(-5),ReplayStart,c));
  Assert.False(LiveBootstrapBarSeed.IsScheduledClosedSpan(PriorClose,PriorClose.AddMinutes(-5),c));
  Assert.False(LiveBootstrapBarSeed.IsScheduledClosedSpan(PriorClose,PriorClose.AddDays(15),c));
 }
 [Fact] public void Historical_artifact_has_no_current_session_admission_and_checks_pins_reference_and_causal_capture()
 {
  var temp=Path.Combine(Path.GetTempPath(),"ifm-unit-historical-carry-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
  try{
   var artifact=new LiveBootstrapHistoricalBars(LiveBootstrapHistoricalBars.CurrentVersion,Current.Contract,Current.RawSymbol,Current.PublisherId,Current.InstrumentId,Current.OriginalIdentity,new(2027,1,1,0,0,0,TimeSpan.Zero),"UnitOnly.ArchiveReceipt",Bars());
   IConfiguration Config(LiveBootstrapHistoricalBars value){var path=Path.Combine(temp,Guid.NewGuid().ToString("N")+".mpk");var bytes=EsDailyBinaryAuditCodec.Encode(value);File.WriteAllBytes(path,bytes);return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"IN04:BootstrapHistoricalBarsPath",path},{"IN04:BootstrapHistoricalBarsSha256",Convert.ToHexStringLower(SHA256.HashData(bytes))}}).Build();}
   var good=Config(artifact);var seed=LiveBootstrapBarSeed.Read(good,Current,Ns(ReplayStart),Calendar(),new Clock());Assert.Equal(artifact.Bars.Length,seed.Bars.Length);Assert.Contains("PinnedHistoricalOnly",seed.Identity);Assert.All(seed.Bars,b=>Assert.Equal(new DateOnly(2026,12,31),b.ValueDate));
   var invalid=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"IN04:BootstrapHistoricalBarsPath",good["IN04:BootstrapHistoricalBarsPath"]},{"IN04:BootstrapHistoricalBarsSha256",new string('0',64)}}).Build();Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Read(invalid,Current,Ns(ReplayStart),Calendar(),new Clock()));
   foreach(var wrong in new[]{artifact with{Contract="ES20261218"},artifact with{InstrumentId=43},artifact with{OriginalReferenceIdentity="Foreign"},artifact with{CapturedAtUtc=Now.AddMinutes(1)},artifact with{CapturedAtUtc=PriorClose.AddMinutes(-1)},artifact with{SourceIdentity=""},artifact with{Bars=artifact.Bars.SetItem(2,artifact.Bars[2] with{ObservationId=artifact.Bars[1].ObservationId})}})Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Read(Config(wrong),Current,Ns(ReplayStart),Calendar(),new Clock()));
   var ambiguous=new ConfigurationBuilder().AddConfiguration(good).AddInMemoryCollection(new Dictionary<string,string?>{{"IN04:BootstrapSeedManifestPath","unused"}}).Build();Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Read(ambiguous,Current,Ns(ReplayStart),Calendar(),new Clock()));
  }finally{Directory.Delete(temp,true);}
 }
 [Fact] public void Missing_open_market_bar_or_duplicate_interval_is_not_a_scheduled_closure()
 {
  var b=Bars();Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.RemoveAt(5),Current.Contract,Ns(ReplayStart),Calendar()));
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.Insert(5,b[4] with{ObservationId=new(Guid.NewGuid())}),Current.Contract,Ns(ReplayStart),Calendar()));
 }
 static async IAsyncEnumerable<LiveBootstrapTrade> Trades([EnumeratorCancellation]CancellationToken token)
 {
  var c=Calendar();var epoch=Guid.NewGuid();long ordinal=0;
  for(var at=ReplayStart;at<=Now;at=at.AddMinutes(1)){
   token.ThrowIfCancellationRequested();var date=c.GetValueDate(at);if(!c.IsTradingDate(date))continue;var session=c.GetSession(date);if(at<session.StartUtc||at>=session.EndUtc)continue;
   var source=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),EntityId=new(Current.Contract,date,AssetTypeId.Futures),SourceDataset="GLBX.MDP3",SourceGenerationId=epoch,EventSource="UnitOnly",ReceivedOn=at.UtcDateTime,UpdateSource=FuturesMarketPriceUpdateSource.Trade,Price=new(Current.Contract,Current.InstrumentId,Current.PublisherId,AssetTypeId.Futures,date,null,new(7400m+(ordinal%11),2,++ordinal,at,at,NormalizedTradeAction.New,StreamEpochId:epoch,TradeOrdinal:ordinal))};yield return new(source,Ns(at),Ns(at));
  }
  await Task.CompletedTask;
 }
}
