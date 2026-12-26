using MessagePack;
using NSubstitute;
using Ifm.SnapshotNativeJournalProducer;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
namespace NativeJournalProducerTests;
public sealed partial class ProducerTests
{
 [Fact]public async Task Original_assembled_trade_freezes_same_normal_command_and_waits_for_actual_consumer()
 {
  var f=new Fixture();using var frame=f.Clock.EnterReplayFrame(f.Run,f.Clock.WorkerGenerationId,Guid.NewGuid());var expected=new FuturesItiOriginalCommandCapture(f.Clock).Capture(f.Source,f.Context,false,false)!;
  var called=false;f.Consumer.ConsumeAsync(Arg.Any<IReadOnlyList<GenerateFuturesItiSignalCommand>>(),Arg.Any<CancellationToken>()).Returns(c=>{var commands=c.Arg<IReadOnlyList<GenerateFuturesItiSignalCommand>>();Assert.Single(commands);Assert.Equal(MessagePackSerializer.Serialize(expected),MessagePackSerializer.Serialize(commands[0]));Assert.Equal(f.Source.Id,MessageOrigins.Get(commands[0])!.CausationId);called=true;return ValueTask.CompletedTask;});
  Assert.True(await f.Producer.ConsumeOriginalPublicationAsync(f.Source,default));Assert.True(called);var receipt=Assert.Single(f.Producer.Receipts);Assert.Equal(1467,receipt.NativeTradeOrdinal);Assert.Equal(f.RawNs,receipt.OriginalEventNs);Assert.Equal(f.Source.Id,receipt.OriginalPublicationId);Assert.Contains("NoStrategyEvaluation",receipt.Delivery);
 }
 [Theory][InlineData(false)][InlineData(true)]public async Task Quote_or_vwap_containing_old_trade_is_not_another_source(bool vwap)
 {
  var f=new Fixture();using var frame=f.Clock.EnterReplayFrame(f.Run,f.Clock.WorkerGenerationId,Guid.NewGuid());var e=vwap?f.Source with{SourceTrade=null}:f.Source with{UpdateSource=FuturesMarketPriceUpdateSource.Quote};
  Assert.False(await f.Producer.ConsumeOriginalPublicationAsync(e,default));Assert.Empty(f.Producer.Receipts);await f.Consumer.DidNotReceiveWithAnyArgs().ConsumeAsync(default!,default);
 }
 [Theory][InlineData("Generation")][InlineData("Epoch")][InlineData("Contract")][InlineData("Id")]
 public async Task Foreign_original_is_rejected_before_source_effect(string part)
 {
  var f=new Fixture();using var frame=f.Clock.EnterReplayFrame(f.Run,f.Clock.WorkerGenerationId,Guid.NewGuid());var e=part switch{"Generation"=>f.Source with{SourceGenerationId=Guid.NewGuid()},"Epoch"=>f.Source with{Price=f.Source.Price with{Trade=f.Source.Price.Trade!.Value with{StreamEpochId=Guid.NewGuid()}}},"Contract"=>f.Source with{EntityId=new("ES20270319",f.Day,AssetTypeId.Futures)},_=>f.Source with{Id=Guid.Empty}};
  await Assert.ThrowsAsync<InvalidDataException>(async()=>await f.Producer.ConsumeOriginalPublicationAsync(e,default));Assert.Empty(f.Producer.Receipts);await f.Consumer.DidNotReceiveWithAnyArgs().ConsumeAsync(default!,default);
 }
 [Fact]public async Task Consumer_fault_has_no_success_receipt_and_is_not_converted_to_quote_or_ready()
 {
  var f=new Fixture();using var frame=f.Clock.EnterReplayFrame(f.Run,f.Clock.WorkerGenerationId,Guid.NewGuid());f.Consumer.ConsumeAsync(Arg.Any<IReadOnlyList<GenerateFuturesItiSignalCommand>>(),Arg.Any<CancellationToken>()).Returns(_=>ValueTask.FromException(new IOException("original journal fault")));
  var e=await Assert.ThrowsAsync<IOException>(async()=>await f.Producer.ConsumeOriginalPublicationAsync(f.Source,default));Assert.Equal("original journal fault",e.Message);Assert.Empty(f.Producer.Receipts);
 }
 [Fact]public void Ordinary_ITI_realtime_family_cannot_be_composed_as_another_source_consumer()
 {
  var f=new Fixture();var registry=Substitute.For<IActorRegistry>();registry.ActorTypes.Returns([typeof(IActor<FuturesItiSignalRealtimeActor>)]);
  Assert.Throws<InvalidDataException>(()=>new NativeJournalPublicationPublisher(Substitute.For<ITickAggregationEventPublisher>(),f.Producer,registry));
 }
 [Fact]public async Task Same_actual_financial_frame_clock_can_supply_original_source_facts_without_a_second_clock_or_financial_permission()
 {
  var f=new Fixture();var generation=Guid.NewGuid();TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyNumber N(string n,string unit)=>new(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyNumericType.Int64,unit,"ControlledClockOnly",n);
  var mapping=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyClockMapping("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio"));
  await using var clock=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotFinancialClock(mapping,f.Run,generation,new(16,64),_=>ValueTask.CompletedTask,f.RawNs+63);
  f.Context.BusinessClock.Returns(clock);var p=new NativeJournalOriginalCommandProducer(f.Context,f.Consumer,clock,"ES20261218",f.Day,f.Epoch,4);using var frame=clock.EnterReplayFrame(f.Run,generation,Guid.NewGuid());
  GenerateFuturesItiSignalCommand? actual=null;f.Consumer.ConsumeAsync(Arg.Any<IReadOnlyList<GenerateFuturesItiSignalCommand>>(),Arg.Any<CancellationToken>()).Returns(c=>{actual=Assert.Single(c.Arg<IReadOnlyList<GenerateFuturesItiSignalCommand>>());return ValueTask.CompletedTask;});
  Assert.True(await p.ConsumeOriginalPublicationAsync(f.Source with{SourceGenerationId=generation},default));Assert.NotNull(actual);var origin=MessageOrigins.Get(actual)!;Assert.Equal(clock.ClockDomainId,origin.ClockDomainId);Assert.Equal(generation,origin.Generation);Assert.Equal(clock.ReplayFrameId,origin.ReplayFrameId);Assert.Equal(clock.GetUtcNow(),origin.OriginatedAtUtc);Assert.Equal(f.RawNs,actual.MorningObservation!.EventTimestampNanoseconds);Assert.NotNull(actual.InputUnavailableReason);
 }
 [Fact]public void An_unscoped_system_clock_cannot_authorize_original_source_delivery()
 {
  var f=new Fixture();f.Context.BusinessClock.Returns(TimeProvider.System);Assert.Throws<InvalidDataException>(()=>new NativeJournalOriginalCommandProducer(f.Context,f.Consumer,TimeProvider.System,"ES20261218",f.Day,f.Epoch,4));
 }
 sealed class Fixture
 {
  public Guid Run=Guid.NewGuid(),Epoch=Guid.NewGuid();public DateOnly Day=new(2026,11,4);public ReplayTimeProvider Clock;public IFuturesItiSignalRealtimeContext Context=Substitute.For<IFuturesItiSignalRealtimeContext>();public IEsDailyOrderedSourceConsumer Consumer=Substitute.For<IEsDailyOrderedSourceConsumer>();public FuturesMarketPriceUpdatedRealtimeEvent Source;public long RawNs;public NativeJournalOriginalCommandProducer Producer;
  public Fixture(){var at=new DateTime(2026,11,4,14,33,0,DateTimeKind.Utc);Clock=new(new DateTimeOffset(at).AddTicks(1),new(Run,1),64);var api=Substitute.For<IMarketDataApi>();Context.MarketDataApi.Returns(api);Context.BusinessClock.Returns(Clock);Context.EsDailySourceConsumer.Returns(Consumer);api.TryGetOnTheRunFuturesContract("ES",out Arg.Any<FuturesContractV3ReadModel>()).Returns(c=>{c[1]=new FuturesContractV3ReadModel{ContractId="ES20261218",Symbol="ES"};return true;});RawNs=checked((at.Ticks-DateTime.UnixEpoch.Ticks)*100+37);Source=new(){Id=Guid.NewGuid(),EntityId=new("ES20261218",Day,AssetTypeId.Futures),UpdateSource=FuturesMarketPriceUpdateSource.Trade,SourceDataset="GLBX.MDP3",SourceGenerationId=Clock.WorkerGenerationId,ReceivedOn=Clock.GetUtcNow().UtcDateTime,Price=new("ES20261218",1,10252,AssetTypeId.Futures,Day,null,new(6002.25m,3,1467,at,at,StreamEpochId:Epoch,TradeOrdinal:1467)),SourceTrade=new FuturesTickTradeDataChangedEvent{TradeData=new(1467,RawNs,RawNs,0,6002250000000,6002.25m,3,(byte)'T',(byte)'B',0)}};Producer=new(Context,Consumer,Clock,"ES20261218",Day,Epoch,4);}
 }
}

