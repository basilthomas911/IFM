using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Definitions;
using Xunit;
using Microsoft.Extensions.Configuration;
public sealed class LiveBootstrapBarSeedTests
{
 static readonly DateTimeOffset Now=new(2026,12,31,20,1,0,TimeSpan.Zero);
 static readonly DateTimeOffset Start=new(2026,12,30,21,0,0,TimeSpan.Zero);
 static long Ns(DateTimeOffset t)=>(t.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>Now;}
 static LiveCurrentInstrumentReference Reference=>new("ES20270319","ESH7",1,42,new(2026,12,31),Ns(Now),"UnitOnly","UnitOnly");
 static ImmutableArray<FuturesTradeSessionBarReadModel> Bars(){var b=ImmutableArray.CreateBuilder<FuturesTradeSessionBarReadModel>();for(var at=Start.AddHours(-4);at<Start;at=at.AddMinutes(5))b.Add(new(){ContractId="ES20270319",ValueDate=new(2026,12,30),TimeFrame=TimeFrameType.FiveMinutes,ObservationId=new(Guid.NewGuid()),IntervalStartUtc=at,IntervalEndUtc=at.AddMinutes(5),CalculatedAtUtc=at.AddMinutes(5),FirstMarketEventUtc=at,LastMarketEventUtc=at.AddMinutes(4),Open=7400,High=7401,Low=7399,Close=7400,IsComplete=true,IsValid=true,LastSourceSequence=Ns(at)});return b.ToImmutable();}
 [Fact] public async Task Afternoon_without_seed_rejects_late_native_owner_but_prior_bars_make_owner_ready_before_RTH()
 {
  var calendar=new CmeFuturesMarketSessionCalendar();var raw=new NativeReplayLiveCurrentFactsCapture(Reference,calendar,new Clock(),Ns(Start),Trades);
  var fail=await Assert.ThrowsAsync<InvalidDataException>(()=>raw.ReadAsync(Reference.Contract,Reference.SessionDate,default));Assert.Contains("NATIVE_OWNER_NOT_READY_BEFORE_RTH",fail.Message);
  var seeded=new NativeReplayLiveCurrentFactsCapture(Reference,calendar,new Clock(),Ns(Start),Trades,new(Bars(),"UnitOnly.PinnedHistoricalBars"));var result=await seeded.ReadAsync(Reference.Contract,Reference.SessionDate,default);
  Assert.True(result.Prefix[0].EventNs<=Ns(new(2026,12,31,14,30,0,TimeSpan.Zero)));Assert.Contains("UnitOnly.PinnedHistoricalBars",result.Bootstrap!.Scope);Assert.True(result.LatestInputs.Atr.IsUsableAt(Reference.Contract,Now.UtcDateTime));Assert.All(result.Prefix,x=>Assert.True(x.EventNs>=Ns(calendar.GetSession(Reference.SessionDate).StartUtc)));
 }
 [Fact] public void Seed_rejects_gap_foreign_contract_overlap_and_invalid_bar(){var c=new CmeFuturesMarketSessionCalendar();var b=Bars();LiveBootstrapBarSeed.Validate(b,Reference.Contract,Ns(Start),c);Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.RemoveAt(5),Reference.Contract,Ns(Start),c));Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.SetItem(5,b[5] with{ContractId="ES20261218"}),Reference.Contract,Ns(Start),c));Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b,Reference.Contract,Ns(Start.AddMinutes(-5)),c));Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.SetItem(5,b[5] with{IsComplete=false}),Reference.Contract,Ns(Start),c));Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b,Reference.Contract,Ns(Start.AddMinutes(5)),c));}
 [Fact] public void Genuine_pinned_prior_capture_supplies_only_historical_bars_ending_at_new_replay_boundary()
 {
  var path=Environment.GetEnvironmentVariable("IFM_IN04_LIVE_ROUNDTRIP_MANIFEST")??throw new InvalidOperationException("Pinned genuine manifest required");var sha=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
  var manifest=LivePreparedSession.Read<LiveSessionPreparationManifest>(new(path,sha,"OfflineSeedProof","PinnedManifest"));var reference=LivePreparedSession.Read<LiveCurrentInstrumentReference>(manifest.CurrentReference);
  var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"IN04:BootstrapSeedManifestPath",path},{"IN04:BootstrapSeedManifestSha256",sha}}).Build();
  var seed=LiveBootstrapBarSeed.Read(config,reference,Ns(Start),new CmeFuturesMarketSessionCalendar());Assert.NotEmpty(seed.Bars);Assert.All(seed.Bars,b=>Assert.True(Ns(b.IntervalEndUtc)<=Ns(Start)));Assert.Equal(Ns(Start),Ns(seed.Bars[^1].IntervalEndUtc));Assert.Contains(sha,seed.Identity);
  var wrong=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"IN04:BootstrapSeedManifestPath",path},{"IN04:BootstrapSeedManifestSha256",new string('0',64)}}).Build();Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Read(wrong,reference,Ns(Start),new CmeFuturesMarketSessionCalendar()));
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Read(config,reference with{InstrumentId=reference.InstrumentId+1},Ns(Start),new CmeFuturesMarketSessionCalendar()));
 }
 [Fact] public void Repeated_identity_wrong_value_date_and_unaligned_interval_are_rejected()
 {
  var c=new CmeFuturesMarketSessionCalendar();var b=Bars();
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.SetItem(5,b[5] with{ObservationId=b[4].ObservationId}),Reference.Contract,Ns(Start),c));
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.SetItem(5,b[5] with{ValueDate=new(2026,12,29)}),Reference.Contract,Ns(Start),c));
  Assert.Throws<InvalidDataException>(()=>LiveBootstrapBarSeed.Validate(b.SetItem(5,b[5] with{IntervalStartUtc=b[5].IntervalStartUtc.AddSeconds(1),IntervalEndUtc=b[5].IntervalEndUtc.AddSeconds(1)}),Reference.Contract,Ns(Start),c));
 }
 static async IAsyncEnumerable<LiveBootstrapTrade> Trades([EnumeratorCancellation]CancellationToken token){var epoch=Guid.NewGuid();long ord=0;var c=new CmeFuturesMarketSessionCalendar();for(var at=Start;at<=Now;at=at.AddMinutes(1)){token.ThrowIfCancellationRequested();var date=c.GetValueDate(at);var sess=c.GetSession(date);if(at<sess.StartUtc||at>=sess.EndUtc)continue;var source=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),EntityId=new("ES20270319",date,AssetTypeId.Futures),SourceDataset="GLBX.MDP3",SourceGenerationId=epoch,EventSource="UnitOnly",ReceivedOn=at.UtcDateTime,UpdateSource=FuturesMarketPriceUpdateSource.Trade,Price=new("ES20270319",42,1,AssetTypeId.Futures,date,null,new(7400m+(ord%11),2,++ord,at,at,NormalizedTradeAction.New,StreamEpochId:epoch,TradeOrdinal:ord))};yield return new(source,Ns(at),Ns(at));}await Task.CompletedTask;}
}



