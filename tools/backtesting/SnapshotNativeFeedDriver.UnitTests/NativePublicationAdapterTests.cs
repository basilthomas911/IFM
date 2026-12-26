using System.Buffers.Binary;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNativeFeedDriver.UnitTests;
public sealed class NativePublicationAdapterTests
{
 [Fact]public async Task Actual_normal_assembler_gets_native_quote_after_independent_source_publication()
 {
  using var f=new Fixture();await f.Adapter.DispatchAsync(f.Input,f.Quote(),f.Identity,f.Root,default);
  var source=Assert.Single(f.Observer.Items);Assert.False(source.HealthObserved);Assert.Equal("NativeReplay.CausalSourcePublication.v1",source.SourceVersion);
  Assert.Null(source.OriginalEventId);Assert.Equal(1408,source.PublicationSequence);Assert.Equal(5999.75m,source.CurrentPrice!.Value.Quote!.Value.BidPrice);
  Assert.Equal(77,source.CurrentPrice.Value.Quote.Value.SourceSequence);Assert.Equal(NativeReplayMarketPublicationAdapter.PublicationHash(f.Quote()),source.OriginalPayloadSha256);
  Assert.Equal(new[]{"source","live-quote","quote-packet"},f.Order);
  f.Root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,f.Barrier.OutstandingCount);
 }
 [Fact]public async Task Observer_failure_does_not_block_existing_normal_trade_router()
 {
  using var f=new Fixture();f.Observer.Throw=true;await f.Adapter.DispatchAsync(f.Input,f.Trade(),f.Identity,f.Root,default);
  Assert.Equal(1,f.Adapter.ObserverFailures);Assert.Contains("live-trade",f.Order);Assert.Contains("FEED.SOURCE_OBSERVER_FAILED:InvalidOperationException",f.Adapter.Diagnostics);
  f.Root.CompleteAfterDurableEffectsRegistered();
 }
 [Fact]public async Task Native_trade_ordinal_provider_sequence_and_raw_ordinal_are_not_aliased()
 {
  using var f=new Fixture();await f.Adapter.DispatchAsync(f.Input,f.Trade(),f.Identity,f.Root,default);
  var source=Assert.Single(f.Observer.Items);Assert.Equal(1408,source.PublicationSequence);Assert.Equal(77,source.CurrentPrice!.Value.Trade!.Value.SourceSequence);Assert.Equal(2007,source.CurrentPrice.Value.Trade.Value.TradeOrdinal);
  f.Root.CompleteAfterDurableEffectsRegistered();
 }
 [Fact]public async Task Foreign_native_generation_is_rejected_before_any_source_observation()
 {
  using var f=new Fixture();var quote=f.Quote();quote.Source.GenerationLow=0;
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Adapter.DispatchAsync(f.Input,quote,f.Identity,f.Root,default).AsTask());Assert.Empty(f.Observer.Items);Assert.Empty(f.Order);
 }
 [Fact]public async Task Foreign_barrier_with_identical_deterministic_frame_id_is_rejected()
 {
  using var f=new Fixture();var other=new ReplayCausalBarrier(f.Identity);var foreign=other.BeginFrame(f.Identity,1);Assert.Equal(f.Root.FrameId,foreign.FrameId);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Adapter.DispatchAsync(f.Input,f.Quote(),f.Identity,foreign,default).AsTask());Assert.Empty(f.Observer.Items);
 }
 [Fact]public async Task Actual_dispatcher_coordinator_and_normal_assembler_keep_all_three_source_ordinals_distinct()
 {
  using var f=new Fixture();f.Root.CompleteAfterDurableEffectsRegistered();var limits=new EsDailyCanonicalLimits(128,1048576,100000);var native=new ControlledEpoch(f);
  var driver=new NativeCausalFeedDriver(new("es",1,42,1,"ES20261218",new(2026,11,4),250000000),f.Clock,f.Barrier,native,f.Adapter,SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,limits),limits,f.Registry);
  var result=await driver.RunComponentAsync([f.Input],f.Clock.GetUtcNow().AddSeconds(1));var input=Assert.Single(result.Frames);
  Assert.Equal(1408UL,input.OriginalRawOrdinal);Assert.Equal(1UL,input.AssignedNativeSequence);Assert.Equal(77U,input.OriginalProviderSequence);
  Assert.Equal(2,input.Publications.Length);Assert.Equal(2007,input.Publications[1].NativeTradeOrdinal);Assert.Equal(77,input.Publications[1].TradeProviderSequence);Assert.Equal(f.Clock.WorkerGenerationId,input.Publications[1].NativeTradeStreamEpoch);
  var frozen=Convert.FromBase64String(input.Publications[1].FrozenPublicationBase64);Assert.Equal(656,frozen.Length);Assert.Equal(input.Publications[1].FrozenPublicationSha256,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(frozen)));
  Assert.Equal(2,f.Observer.Items.Count);Assert.Equal(new ulong[]{1},native.Acknowledged);Assert.False(result.FullFeedIntegrationAccepted);Assert.Equal(0,f.Barrier.OutstandingCount);
 }
 [Fact]public async Task Existing_pure_primer_keeps_native_head_without_business_publication_or_counter_reconstruction()
 {
  using var f=new Fixture();f.Root.CompleteAfterDurableEffectsRegistered();var limits=new EsDailyCanonicalLimits(128,1048576,100000);var native=new ControlledEpoch(f);
  var driver=new NativeCausalFeedDriver(new("es",1,42,1,"ES20261218",new(2026,11,4),250000000),f.Clock,f.Barrier,native,f.Adapter,SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,limits),limits,f.Registry);
  var first=At(f.Input,10,f.Input.AvailabilityNs);var second=At(f.Input,11,f.Input.AvailabilityNs+100);var start=f.Clock.GetUtcNow().AddSeconds(1);
  var prepared=await driver.PrimeInitializationComponentAsync([first,second],start);
  Assert.Equal(2UL,prepared.ActualNativeInputs);Assert.Equal(2,prepared.ActualInitialPublications);Assert.Single(prepared.ActualInitialReadCut.Values);Assert.Empty(f.Observer.Items);Assert.Empty(f.Order);Assert.Equal(1,native.Warmups);
  var next=At(f.Input,1408,(start.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);var result=await driver.RunComponentAsync([next],start.AddSeconds(1));
  Assert.Equal(new ulong[]{1,2,3},native.Acknowledged);Assert.Equal(3UL,Assert.Single(result.Frames).AssignedNativeSequence);Assert.Equal(1408UL,result.Frames[0].OriginalRawOrdinal);Assert.Equal(2,f.Observer.Items.Count);
 }
 [Fact]public async Task Initial_preparation_is_single_use_and_cannot_be_replayed()
 {
  using var f=new Fixture();f.Root.CompleteAfterDurableEffectsRegistered();var limits=new EsDailyCanonicalLimits(128,1048576,100000);var native=new ControlledEpoch(f);
  var driver=new NativeCausalFeedDriver(new("es",1,42,1,"ES20261218",new(2026,11,4),250000000),f.Clock,f.Barrier,native,f.Adapter,SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,limits),limits);
  var start=f.Clock.GetUtcNow().AddSeconds(1);await driver.PrimeInitializationComponentAsync([f.Input],start);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>driver.PrimeInitializationComponentAsync([f.Input],start));Assert.Equal(1,native.Warmups);
 }
 static ReplayScheduledInput<ReplayMarketFrame> At(ReplayScheduledInput<ReplayMarketFrame> input,ulong ordinal,long at)
 {var raw=input.Payload;raw.Ordinal=ordinal;raw.AvailableNs=at;raw.EventNs=at-200;raw.ReceiveNs=at-100;return input with{SourceOrdinal=(long)ordinal,AvailabilityNs=at,EventNs=raw.EventNs,ReceiveNs=raw.ReceiveNs,Payload=raw};}
 [Fact]public async Task Failed_initial_preparation_cannot_admit_business_as_an_empty_fresh_epoch()
 {
  using var f=new Fixture();f.Root.CompleteAfterDurableEffectsRegistered();var limits=new EsDailyCanonicalLimits(128,1048576,100000);var native=new ControlledEpoch(f);
  var driver=new NativeCausalFeedDriver(new("es",1,42,1,"ES20261218",new(2026,11,4),250000000),f.Clock,f.Barrier,native,f.Adapter,SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,limits),limits);
  var start=f.Clock.GetUtcNow().AddSeconds(1);await Assert.ThrowsAsync<InvalidDataException>(()=>driver.PrimeInitializationComponentAsync([f.Input with{SourceOrdinal=999}],start));
  await Assert.ThrowsAsync<InvalidOperationException>(()=>driver.RunComponentAsync([f.Input],start));Assert.Empty(native.Acknowledged);Assert.Equal(0,native.Warmups);Assert.Empty(f.Observer.Items);
 }
 sealed class ControlledEpoch(Fixture f):IReplayMarketEpoch
 {
  public Guid Generation=>f.Clock.WorkerGenerationId;public readonly List<ulong>Acknowledged=[];public int Warmups;
  public void Register(uint i,ushort p,string c,long t,bool v)=>throw new NotSupportedException();public void RegisterSource(uint s,ReadOnlySpan<uint> i)=>throw new NotSupportedException();public void CompleteWarmup(uint i)=>Warmups++;
  public void AdvanceClock(DateTimeOffset at){}public ReplayPublications Apply(ReplayMarketFrame frame)=>frame.Warmup==1?new(0,false,default,default):new(2,false,Match(f.Quote(),frame),Match(f.Trade(),frame));public void Acknowledge(ulong seq)=>Acknowledged.Add(seq);public void StopAdmission(){}public void Dispose(){}
  static unsafe LivePublication Match(LivePublication value,ReplayMarketFrame raw){value.Source.Fields[0]=raw.ProviderSequence;value.Source.Fields[1]=raw.EventNs;value.Source.Fields[2]=raw.ReceiveNs;value.Fields[1]=raw.ProviderSequence;value.Fields[2]=raw.EventNs/100;value.Fields[3]=raw.ReceiveNs/100;value.Fields[14]=raw.ProviderSequence;value.Fields[15]=raw.EventNs/100;value.Fields[16]=raw.ReceiveNs/100;return value;}
 }
 sealed class Observer(List<string> order):IFuturesMarketSourceObserver
 {
  public bool Throw;public readonly List<FuturesMarketSourceObservation> Items=[];
  public void Observe(FuturesMarketSourceObservation value){if(Throw)throw new InvalidOperationException("controlled source failure");Items.Add(value);order.Add("source");}
 }
 sealed class Fixture:IDisposable
 {
  public readonly ReplayGeneration Identity=new(Guid.NewGuid(),1);public readonly ReplayTimeProvider Clock;public readonly ReplayCausalBarrier Barrier;public readonly ReplayCausalBarrier.Work Root;public readonly ReplayCausalWorkRegistry Registry;
  public readonly List<string> Order=[];public readonly Observer Observer;public readonly NativeReplayMarketPublicationAdapter Adapter;public readonly ReplayScheduledInput<ReplayMarketFrame> Input;
  readonly ReplayFuturesPublicationSink sink;readonly TickQuoteBufferPool pool;
  public Fixture()
  {
   var at=new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero);Clock=new(at,Identity,64);Barrier=new(Identity,64);Root=Barrier.BeginFrame(Identity,1);Observer=new(Order);
   var publisher=Substitute.For<ITickAggregationEventPublisher>();publisher.IsRunning.Returns(true);
   publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>()).Returns(call=>{Order.Add("quote-packet");call.Arg<ITickQuoteBufferLease>().Dispose();return ValueTask.CompletedTask;});
   var live=Substitute.For<ITickLiveEventPublisher>();live.PublishAsync(Arg.Any<LiveTickQuoteServiceEvent>(),Arg.Any<CancellationToken>()).Returns(_=>{Order.Add("live-quote");return ValueTask.CompletedTask;});live.PublishAsync(Arg.Any<LiveTickTradeServiceEvent>(),Arg.Any<CancellationToken>()).Returns(_=>{Order.Add("live-trade");return ValueTask.CompletedTask;});
   var router=new TickLiveRouter(live);router.Activate("ES20261218");pool=new([(1,4)]);
   sink=new(Clock,Barrier,new(2026,11,4),new("GLBX.MDP3",new(2026,11,4),1,42,"ES20261218",AssetTypeId.Futures),publisher,pool,router,()=>true);
   Registry=new(Clock,Barrier);Adapter=new(new("es",1,42,1,"ES20261218",new(2026,11,4),250000000),Clock,Barrier,Registry,sink,Observer);
   var ns=(at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;var raw=new ReplayMarketFrame{Source=1,Ordinal=1408,AvailableNs=ns,EventNs=ns-200,ReceiveNs=ns-100,Instrument=42,Publisher=1,Schema=2,ProviderSequence=77,Presence=3,Price=6000000000000,TradeSize=2,Action=(byte)'T',Side=(byte)'B',Bid=5999750000000,Ask=6000250000000,BidSize=4,AskSize=5,BidCount=1,AskCount=1};Input=new(ns,raw.EventNs,raw.ReceiveNs,"es",1408,ReplayInputPriority.MarketData,raw);
  }
  public unsafe LivePublication Quote()
  {
   var bytes=Clock.WorkerGenerationId.ToByteArray();var value=new LivePublication{Size=656,Flags=3,Update=1,Source=new(){Size=128,Lane=MarketDataLane.FuturesGlbx,Kind=1,Instrument=42,GenerationLow=BinaryPrimitives.ReadUInt64LittleEndian(bytes),GenerationHigh=BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8))}};
   var ticks=Clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks;value.Fields[0]=20261104;value.Fields[1]=77;value.Fields[2]=ticks-2;value.Fields[3]=ticks-1;value.Fields[4]=ticks;value.Fields[5]=1;value.Fields[6]=5999750000000;value.Fields[7]=4;value.Fields[8]=1;value.Fields[9]=1;value.Fields[10]=6000250000000;value.Fields[11]=5;value.Fields[12]=1;value.Fields[63]=ticks;
   value.Source.Fields[0]=77;value.Source.Fields[1]=Input.EventNs;value.Source.Fields[2]=Input.ReceiveNs;value.Source.Fields[4]=1;value.Source.Fields[5]=5999750000000;value.Source.Fields[6]=6000250000000;value.Source.Fields[7]=4;value.Source.Fields[8]=5;value.Source.Fields[9]=1;value.Source.Fields[10]=1;return value;
  }
  public unsafe LivePublication Trade()
  {
   var value=Quote();value.Flags=7;value.Update=3;value.Source.Kind=2;value.Source.Fields[5]=6000000000000;value.Source.Fields[6]=2;value.Source.Fields[7]=(byte)'T';value.Source.Fields[8]=(byte)'B';value.Source.Fields[9]=0;
   value.Fields[14]=77;value.Fields[15]=value.Fields[2];value.Fields[16]=value.Fields[3];value.Fields[17]=6000000000000;value.Fields[18]=2;value.Fields[22]=(long)value.Source.GenerationLow;value.Fields[23]=(long)value.Source.GenerationHigh;value.Fields[24]=2007;return value;
  }
  public void Dispose(){sink.Dispose();pool.Dispose();}
 }
}
