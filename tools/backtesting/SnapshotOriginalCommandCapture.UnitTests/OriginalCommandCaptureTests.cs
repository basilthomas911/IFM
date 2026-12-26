using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
namespace NormalCommandCaptureTests;
public sealed class OriginalCommandCaptureTests
{
 [Theory][InlineData(false,false)][InlineData(true,false)][InlineData(false,true)][InlineData(true,true)]
 public void Extracted_normal_producer_matches_pinned_original_bytes_and_origins(bool staged,bool verified)
 {
  var f=new Fixture();using var frame=f.Clock.EnterReplayFrame(f.Run,f.Clock.WorkerGenerationId,Guid.NewGuid());var old=new OriginalFrozenSourceFactory(f.Context,f.Clock);if(verified)old.VerifyEpoch(f.Epoch);
  var original=old.Capture(f.Source,staged)!;var actual=new FuturesItiOriginalCommandCapture(f.Clock).CaptureWithOrigin(f.Source,f.Context,staged,verified)!;
  Assert.Equal(MessagePackSerializer.Serialize(original),MessagePackSerializer.Serialize(actual));var oldOrigin=MessageOrigins.Get(original)!;var newOrigin=MessageOrigins.Get(actual)!;Assert.Equal(new MessageOrigin(oldOrigin.OriginatedAtUtc,oldOrigin.ClockDomainId,oldOrigin.RunId,oldOrigin.Generation,oldOrigin.CausationId,oldOrigin.ReplayFrameId,newOrigin.ReplayMessageId),newOrigin);Assert.NotEqual(Guid.Empty,oldOrigin.ReplayMessageId);Assert.NotEqual(Guid.Empty,newOrigin.ReplayMessageId);Assert.Equal(f.Source.Id,actual.MorningObservation!.SourceId);Assert.Equal(f.RawNs,actual.MorningObservation.EventTimestampNanoseconds);Assert.Equal(verified,actual.VerifiedEpochStart);Assert.True(actual.InputsFrozen);
  Assert.Null(actual.EsDailyInputs);Assert.NotNull(actual.InputUnavailableReason);Assert.Equal(f.Clock.WorkerGenerationId,MessageOrigins.Get(actual)!.Generation);
 }
 [Fact]public void Missing_current_metadata_is_explicit_input_absence_and_does_not_fabricate_ready()
 {
  var f=new Fixture(false);var old=new OriginalFrozenSourceFactory(f.Context,f.Clock).Capture(f.Source,false)!;var actual=new FuturesItiOriginalCommandCapture(f.Clock).CaptureWithOrigin(f.Source,f.Context,false,false)!;
  Assert.Equal(MessagePackSerializer.Serialize(old),MessagePackSerializer.Serialize(actual));Assert.False(actual.MorningObservation!.ContractVerified);Assert.Equal("ITI current ES contract metadata is not ready.",actual.InputUnavailableReason);
 }
 [Theory][InlineData("Entity")][InlineData("Epoch")][InlineData("Dataset")]
 public void Genuine_original_source_scope_rejections_remain_exact(string dimension)
 {
  var f=new Fixture();var source=dimension switch{"Entity"=>f.Source with{EntityId=new("ES20270319",f.Day,AssetTypeId.Futures)},"Epoch"=>f.Source with{Price=f.Source.Price with{Trade=f.Source.Price.Trade!.Value with{StreamEpochId=Guid.Empty}}},_=>f.Source with{SourceDataset=""}};
  var old=Assert.Throws<InvalidOperationException>(()=>new OriginalFrozenSourceFactory(f.Context,f.Clock).Capture(source,false));var current=Assert.Throws<InvalidOperationException>(()=>new FuturesItiOriginalCommandCapture(f.Clock).Capture(source,f.Context,false,false));Assert.Equal(old.Message,current.Message);
 }
 [Fact]public void Genuine_completed_cohort_preserves_all_frozen_numeric_and_original_observation_bytes()
 {
  const string contract="ES20271217";var f=new Fixture(contract:contract);var end=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);
  var metadata=new TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketAnalyticsSignalMetadata{ContractId=contract,ValueDate=f.Day,ObservationId=new(Guid.NewGuid()),SignalKey=new(TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketSeriesIdentity.ForContract(contract),TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketAnalyticsSignalKind.Ema,TimeFrameType.FiveMinutes,"normal-extraction-test"),MarketDataAsOfUtc=end.AddTicks(-1),CalculatedAtUtc=end.AddMilliseconds(100),SourceSequence=7,IsValid=true};
  var ema=new TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal.FuturesEmaSignalReadModel{Metadata=metadata,IsWarm=true,Ema20=6000,Ema50=5990,Ema200=5980,Price=6002.25m};
  var atr=new TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.FuturesAtrSignalReadModel{ContractId=contract,ValueDate=f.Day,TimePeriod=TimeFrameType.FiveMinutes,PeriodLength=14,AtrValue=17,IsWarm=true,FuturesPrice=6002.25m,Metadata=metadata with{SignalKey=metadata.SignalKey with{SignalKind=TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketAnalyticsSignalKind.Atr}}};
  TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery.RegimeDiscoverySignalCacheAdapter.Publish(ema);TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery.RegimeDiscoverySignalCacheAdapter.Publish(atr);
  var expected=new OriginalFrozenSourceFactory(f.Context,f.Clock).Capture(f.Source,false)!;var actual=new FuturesItiOriginalCommandCapture(f.Clock).Capture(f.Source,f.Context,false,false)!;
  Assert.Equal(MessagePackSerializer.Serialize(expected),MessagePackSerializer.Serialize(actual));Assert.NotNull(actual.EsDailyInputs);Assert.Equal(17,actual.DailyAtr!.Value);Assert.Equal(metadata.ObservationId.Value,actual.MorningObservation!.EmaObservationId);Assert.Equal(f.RawNs,actual.MorningObservation.EventTimestampNanoseconds);Assert.Null(actual.InputUnavailableReason);
 }
 [Fact]public void Different_current_contract_preserves_original_null_admission_outcome()
 {
  var f=new Fixture();var source=f.Source with{Price=f.Source.Price with{ContractId="ES20270319"}};
  Assert.Null(new OriginalFrozenSourceFactory(f.Context,f.Clock).Capture(source,false));Assert.Null(new FuturesItiOriginalCommandCapture(f.Clock).Capture(source,f.Context,false,false));
 }
 sealed class Fixture
 {
  public Guid Run=Guid.NewGuid(),Epoch=Guid.NewGuid();public DateOnly Day=new(2026,11,4);public ReplayTimeProvider Clock;public IFuturesItiSignalRealtimeContext Context=Substitute.For<IFuturesItiSignalRealtimeContext>();public FuturesMarketPriceUpdatedRealtimeEvent Source;public long RawNs;
  public Fixture(bool metadata=true,string contract="ES20261218"){var at=new DateTime(2026,11,4,14,33,0,DateTimeKind.Utc);Clock=new(new DateTimeOffset(at).AddTicks(1),new(Run,1),64);var api=Substitute.For<IMarketDataApi>();Context.MarketDataApi.Returns(api);Context.BusinessClock.Returns(Clock);
   api.TryGetOnTheRunFuturesContract("ES",out Arg.Any<FuturesContractV3ReadModel>()).Returns(call=>{call[1]=new FuturesContractV3ReadModel{ContractId=contract,Symbol="ES"};return metadata;});
   RawNs=checked((at.Ticks-DateTime.UnixEpoch.Ticks)*100+37);
   Source=new(){Id=Guid.NewGuid(),EntityId=new(contract,Day,AssetTypeId.Futures),UpdateSource=FuturesMarketPriceUpdateSource.Trade,SourceDataset="GLBX.MDP3",SourceGenerationId=Clock.WorkerGenerationId,ReceivedOn=Clock.GetUtcNow().UtcDateTime,
    Price=new(contract,1,10252,AssetTypeId.Futures,Day,null,new(6002.25m,3,1407,at,at,StreamEpochId:Epoch,TradeOrdinal:1407)),SourceTrade=new FuturesTickTradeDataChangedEvent{TradeData=new(1407,RawNs,RawNs,0,6002250000000,6002.25m,3,(byte)'T',(byte)'B',0)}};
  }
 }
}





