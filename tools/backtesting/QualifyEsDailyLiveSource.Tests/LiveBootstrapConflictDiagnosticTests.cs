using System.Runtime.CompilerServices;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Definitions;
using Xunit;

public sealed class LiveBootstrapConflictDiagnosticTests
{
 static readonly DateTimeOffset Now=new(2026,12,31,16,0,0,TimeSpan.Zero);
 static readonly Guid Epoch=Guid.Parse("9cdd17df-bf1a-4a23-bfbd-853883fb8dbb");
 static long Ns(DateTimeOffset value)=>(value.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 static long Replay=>Ns(Now.AddHours(-23));
 static long Valid=>Replay+1_000_000_000;
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>Now;}
 static LiveCurrentInstrumentReference Reference()=>new("ES20270319","ESH7",1,42,new(2026,12,31),Ns(Now.AddSeconds(-1)),"UnitOnly","UnitOnly");
 static LiveBootstrapTrade Row(long eventNs,long? receiveNs=null,long ordinal=1,Guid? epoch=null,string contract="ES20270319")
 {
  var at=DateTimeOffset.UnixEpoch.AddTicks(eventNs/100);var receive=DateTimeOffset.UnixEpoch.AddTicks((receiveNs??eventNs)/100);
  var date=new CmeFuturesMarketSessionCalendar().GetValueDate(at);var actualEpoch=epoch??Epoch;
  var source=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),EntityId=new(contract,date,AssetTypeId.Futures),SourceDataset="GLBX.MDP3",SourceGenerationId=actualEpoch,EventSource="UnitOnly.UntrustedTextMustNotBeLogged",ReceivedOn=receive.UtcDateTime,UpdateSource=FuturesMarketPriceUpdateSource.Trade,
   Price=new(contract,42,1,AssetTypeId.Futures,date,null,new(7500m,2,ordinal,at,receive,NormalizedTradeAction.New,StreamEpochId:actualEpoch,TradeOrdinal:ordinal))};
  return new(source,eventNs,receiveNs??eventNs);
 }
 static async IAsyncEnumerable<LiveBootstrapTrade> Frames(LiveBootstrapTrade[] rows,[EnumeratorCancellation]CancellationToken token)
 {foreach(var row in rows){token.ThrowIfCancellationRequested();yield return row;}await Task.CompletedTask;}
 static Task<LiveCurrentFactsCapture> Read(LiveCurrentInstrumentReference reference,params LiveBootstrapTrade[] rows)
  =>new NativeReplayLiveCurrentFactsCapture(reference,new CmeFuturesMarketSessionCalendar(),new Clock(),Replay,ct=>Frames(rows,ct)).ReadAsync(reference.Contract,new(2026,12,31),default);

 [Theory]
 [InlineData("Contract")][InlineData("Publisher")][InlineData("Instrument")][InlineData("BeforeRequestedReplay")]
 [InlineData("EventRegression")][InlineData("FutureEvent")][InlineData("ReceiveBeforeEvent")]
 [InlineData("EmptyEpoch")][InlineData("OrdinalGap")][InlineData("EpochChanged")]
 public async Task Exact_unchanged_rejection_predicate_is_identified(string fault)
 {
  var reference=Reference();LiveBootstrapTrade[] rows=fault switch{
   "Contract"=>[Row(Valid,contract:"UnitOnly.ContractDoNotExpose")],
   "Publisher"=>[Row(Valid)],"Instrument"=>[Row(Valid)],
   "BeforeRequestedReplay"=>[Row(Replay-100)],
   "EventRegression"=>[Row(Valid+100),Row(Valid,ordinal:2)],
   "FutureEvent"=>[Row(Ns(Now)+100)],
   "ReceiveBeforeEvent"=>[Row(Valid,Valid-1)],
   "EmptyEpoch"=>[Row(Valid,epoch:Guid.Empty)],
   "OrdinalGap"=>[Row(Valid,ordinal:2)],
   "EpochChanged"=>[Row(Valid),Row(Valid+100,ordinal:2,epoch:Guid.NewGuid())],
   _=>throw new InvalidOperationException()};
  if(fault=="Publisher")reference=reference with{PublisherId=2};
  if(fault=="Instrument")reference=reference with{InstrumentId=43};
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>Read(reference,rows));
  Assert.StartsWith("IN04.LIVE.BOOTSTRAP_RAW_SOURCE_CONFLICT["+fault+"]",error.Message);
  Assert.Contains("eventNs=",error.Message);Assert.Contains("receiveNs=",error.Message);Assert.Contains("physicalNowNs=",error.Message);
  Assert.Contains("ordinal=",error.Message);Assert.Contains("expectedOrdinal=",error.Message);
  Assert.DoesNotContain("ContractDoNotExpose",error.Message);Assert.DoesNotContain("UntrustedTextMustNotBeLogged",error.Message);
 }
 [Fact]public async Task Valid_coordinates_still_pass_raw_guard_without_fabricating_warmup()
 {
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>Read(Reference(),Row(Valid)));
  Assert.Contains("BOOTSTRAP_WARM_COHORT_UNAVAILABLE",error.Message);Assert.DoesNotContain("RAW_SOURCE_CONFLICT",error.Message);
 }
}
