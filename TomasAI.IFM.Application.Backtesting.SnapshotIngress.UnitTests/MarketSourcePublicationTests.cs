using System.Collections.Immutable;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.EventProjector;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using static SnapshotAdapterFixture;
public sealed class MarketSourcePublicationTests
{
 const string Contract="ES20261218";static readonly DateOnly Date=new(2026,11,4);static DateTimeOffset Time(long ns)=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);
 sealed class Clock:TimeProvider{public DateTimeOffset Now=Time(At);public override DateTimeOffset GetUtcNow()=>Now;}
 static EsDailySnapshotCaptureTrigger Trigger(long cut)=>new("SourceComponent","ES.Daily",Guid.Parse("08072c52-c1e9-45cb-b6ca-00d32b12f4ac"),KnowledgeCutNs:cut,EventNs:cut,SignalCreatedNs:cut,InstrumentFacts:P(new EsDailyInstrumentSession{Contract=P(Contract),ValueDate=P("2026-11-04")}));
 internal static FuturesMarketSourceObservation Price(long at,decimal value,string generation="generation1")=>new(Contract,Date,generation,1,Time(at),Time(at),new(Contract,42,1,AssetTypeId.Futures,Date,new(value-.25m,4,value+.25m,5,1,1,17,Time(at-1000),Time(at-500)),new(value,2,18,Time(at-900),Time(at-400))),new(true,true,generation,Date,Time(at),1),"ControlledAcceptedSource",Guid.Parse("76960df1-36a6-4140-882e-4d6bd3903cf9"),new string('a',64));
 [Fact]public void FutureSourceHeadCannotReplaceOriginalCutAndAllFourSnapshotsRetainFactsWithoutNativeView()
 {
  var memory=new EsDailySnapshotMarketMemory(8);memory.Observe(Price(At,6000m));memory.Observe(Price(At+10000,7000m));var trigger=Trigger(At);var publication=memory.Read(trigger,Contract,Date,At)!;var snapshots=EsDailySnapshotCapture.Capture(trigger,null,Limits,[publication]);Assert.Equal(4,snapshots.Length);Assert.All(snapshots,s=>{Assert.Equal("5999.75",s.Market.Value!.Bid.Value!.ExactText);Assert.Equal("17",s.Market.Value.QuoteReceipt.Value!.SourceOrdinal.Value!.ExactText);Assert.Equal((At-1000).ToString(),s.Market.Value.QuoteReceipt.Value.EventNs.Value!.ExactText);Assert.Equal(At.ToString(),s.Market.Value.QuoteReceipt.Value.AvailableNs.Value!.ExactText);Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,s.DcIndicators.Status);});
 }
 [Fact]public void NewFeedGenerationFencesPriorQuoteAndBoundedEvictionNeverReadsLatestFallback(){var memory=new EsDailySnapshotMarketMemory(2);memory.Observe(Price(At,6000));var health=Price(At+10000,0,"generation2") with{CurrentPrice=null,Health=new(false,false,"generation2",Date,Time(At+10000),2)};memory.Observe(health);var t=Trigger(At+10000);var fields=memory.Read(t,Contract,Date,t.KnowledgeCutNs!.Value)!.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,fields.QuoteReceipt.Status);Assert.False(fields.FeedHealthy.Value!.Value);memory.Observe(Price(At+20000,8000,"generation2"));Assert.Null(memory.Read(Trigger(At),Contract,Date,At));Assert.Equal(1,memory.Evictions);}
 [Fact]public void ActualAtrProjectorPublicationRetainsCheckpointOriginalBitsAndUnreadyFlags()
 {
  var memory=new EsDailySnapshotMarketMemory(4);var clock=new Clock();var source=new FuturesAtrSignalGeneratedEvent{Id=Guid.NewGuid(),EventId=73,CreatedOn=Time(At-2000).UtcDateTime,ReceivedOn=Time(At-1000).UtcDateTime,FuturesAtrSignal=new(){ContractId=Contract,ValueDate=Date,TimePeriod=TimeFrameType.FiveMinutes,PeriodLength=14,AtrValue=double.BitDecrement(10),IsWarm=false,Metadata=new(){SchemaVersion=1,IsValid=false,SourceSequence=47,CalculatedAtUtc=Time(At-3000),MarketDataAsOfUtc=Time(At-4000),CalculationVersion="OriginalWilder.v1",StreamEpochId=Guid.NewGuid()}},FuturesAtrCheckpoint=new(){LastIntervalEndUtc=Time(At-180_000_000_000)}};
  FuturesAtrSourcePublication.Publish(source,[memory],clock);var fields=memory.Read(Trigger(At),Contract,Date,At)!.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!.CurrentIndicators.Value!;Assert.Equal(BitConverter.DoubleToUInt64Bits(source.FuturesAtrSignal.AtrValue).ToString("x16"),fields.Atr14.Value!.BitsHex);Assert.False(fields.Warm.Value!.Value);Assert.False(fields.Valid.Value!.Value);Assert.Equal((At-180_000_000_000).ToString(),fields.BarEndNs.Value!.ExactText);Assert.Equal(At.ToString(),fields.PublishedNs.Value!.ExactText);Assert.Equal(source.Id.ToString("D"),fields.AtrReceipt.Value!.EventId.Value);Assert.Equal("73",fields.AtrReceipt.Value.LogId.Value!.ExactText);
 }
 [Fact]public void ActualMirrorCallbackPublishesAcceptedPriceButNeverObsoleteCatchupOrRejectedEpoch()
 {
  var memory=new EsDailySnapshotMarketMemory(16);var clock=new Clock();using var options=new TomasAI.IFM.Application.MarketData.OptionChainCache.OptionChainCache();var mirror=new MarketDataReadMirror(options,clock,[memory]);var worker=Guid.NewGuid();var generation=Guid.NewGuid();
  var manifest=new DatasetSubscriptionManifest("GLBX.MDP3",Date,1,[new(){DomainContractId=Contract,ProviderContractName="ESZ6",RootSymbol="ES",Dataset="GLBX.MDP3",AssetTypeId=AssetTypeId.Futures}]);
  var status=new MarketDataDatasetStatus("Futures","GLBX.MDP3",worker,generation,10,true,true,"Healthy",null,Date);
  var boot=new MarketDataReadSnapshot(new(true,Date,[status],Guid.NewGuid(),1),[manifest],[new(Contract,"Controlled ES contract","ES","ESZ6","FUT","USD","CME","50",new(2026,12,18),true,true)],[]);Assert.True(mirror.Apply(boot));
  DatasetPublicationEnvelope Frame(long sequence,decimal price)=>new(){Dataset="GLBX.MDP3",ValueDate=Date,WorkerInstanceId=worker,GenerationId=generation,ManifestRevision=1,PublicationSequence=sequence,Kind=DatasetPublicationKind.MarketPrice,Payload=MessagePackSerializer.Serialize(new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),Price=Price(At,price).CurrentPrice!.Value})};
  var latest=Frame(10,6000);Assert.True(mirror.Apply(boot with{Status=boot.Status with{Revision=2},CurrentValues=[latest]}));Assert.True(mirror.Accept(Frame(5,7000)));Assert.False(mirror.Accept(Frame(11,8000) with{GenerationId=Guid.NewGuid()}));var facts=memory.Read(Trigger(At),Contract,Date,At)!.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;Assert.Equal("5999.75",facts.Bid.Value!.ExactText);Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(latest.Payload)),facts.QuoteReceipt.Value!.PayloadSha256.Value);Assert.Equal(0,mirror.SourceObserverFailures);
 }
}



