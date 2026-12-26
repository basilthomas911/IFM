using System.Runtime.InteropServices;
using System.Text.Json;
using System.Security.Cryptography;
using Ifm.SnapshotNativeJournalOwner;
using Ifm.SnapshotNativeJournalRoot;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using NSubstitute;
using Ifm.SnapshotNativeJournalProducer;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
namespace NativeBootstrapTests;
public sealed class BootstrapTests
{
 sealed class End:IReplayPublicationSink{public ValueTask DispatchAsync(LivePublication p,ReplayGeneration g,ReplayCausalBarrier.Work f,CancellationToken t)=>ValueTask.CompletedTask;}
 sealed class Fixture:IAsyncDisposable
 {
  internal ReplayTimeProvider Clock;internal ReplayCausalBarrier Barrier;internal ReplayMarketState Market;internal NativeJournalReadonlyApi Api;internal NativeJournalMarketBootstrap Bootstrap;internal ReplayScheduledInput<ReplayMarketFrame> Input;internal LivePublication Publication,TradePublication;
  internal Fixture(TimeSpan? maximumAge=null)
  {
   using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"first-original-native-publication.json")));var j=doc.RootElement;var raw=Convert.FromBase64String(j.GetProperty("Publication").GetProperty("Base64").GetString()!);Assert.Equal(j.GetProperty("Publication").GetProperty("Sha256").GetString(),Convert.ToHexStringLower(SHA256.HashData(raw)));Publication=MemoryMarshal.Read<LivePublication>(raw);TradePublication=MemoryMarshal.Read<LivePublication>(Convert.FromBase64String(j.GetProperty("TradePublication").GetProperty("Base64").GetString()!));
   Clock=new(Publication.ObservedAtUtc,new(j.GetProperty("RunId").GetGuid(),j.GetProperty("Generation").GetInt64()),64);Assert.Equal(j.GetProperty("NativeEpoch").GetGuid(),Clock.WorkerGenerationId);Barrier=new(Clock.Identity,64);
   Market=new(Clock,Barrier,new(2026,11,4),[new("ES20261218",10252,1,MarketDataLane.FuturesGlbx)],new End());
   var model=new FuturesContractV3ReadModel{ContractId="ES20261218",Symbol="ES",Currency="USD",Dataset="GLBX.MDP3",MultiplierValue=50,TickSize=.25m,SchemaVersion=1,EvidenceId="ControlledEconomicsForOriginalPublicationComponent",LastTradeDate=new(2026,12,18),OnTheRun=true};
   var admissions=new DatasetWorkerAdmissionRegistry();var admission=new DatasetWorkerAdmission("GLBX.MDP3",new(2026,11,4),Clock.Identity.RunId,Clock.WorkerGenerationId,1);admissions.Admit(admission);
   Api=new(model,10252,Market,Clock,maximumAge??TimeSpan.FromSeconds(5),Environment.ProcessId,()=>true,admissions,admission);Bootstrap=new(Api,Market,"ES20261218",new(2026,11,4));
   var f=j.GetProperty("Frame");var frame=new ReplayMarketFrame{Ordinal=f.GetProperty("Ordinal").GetUInt64(),EventNs=f.GetProperty("EventNs").GetInt64(),ReceiveNs=f.GetProperty("ReceiveNs").GetInt64(),AvailableNs=f.GetProperty("AvailableNs").GetInt64()};
   Input=new(frame.AvailableNs,frame.EventNs,frame.ReceiveNs,"GLBX.MDP3",(long)frame.Ordinal,ReplayInputPriority.MarketData,frame);
  }
  public async ValueTask DisposeAsync(){await Api.DisposeAsync();Market.Dispose();}
 }
 [Fact]public async Task Empty_actual_read_view_still_rejects_normal_api_start()
 {
  await using var f=new Fixture();await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>f.Api.StartAsync(new(2026,11,4),default));Assert.Null(f.Bootstrap.Receipt);
 }
 [Fact]public async Task Original_native_quote_and_statistics_bootstrap_normal_api_before_first_assembler_without_extra_apply()
 {
  await using var f=new Fixture();var work=f.Barrier.BeginFrame(f.Clock.Identity,1);using var scope=f.Clock.EnterReplayFrame(f.Clock.Identity.RunId,f.Clock.WorkerGenerationId,work.FrameId);
  await f.Market.DispatchAsync(f.Publication,f.Clock.Identity,work,default);await f.Bootstrap.StartAfterOriginalPublicationAsync(f.Input,f.Publication,default);Assert.Null(f.Bootstrap.Receipt);await f.Market.DispatchAsync(f.TradePublication,f.Clock.Identity,work,default);await f.Bootstrap.StartAfterOriginalPublicationAsync(f.Input,f.TradePublication,default);
  var receipt=Assert.IsType<NativeJournalMarketBootstrapReceipt>(f.Bootstrap.Receipt);Assert.Equal(1UL,receipt.OriginalRawOrdinal);Assert.Single(f.Market.CaptureReadCut().Values);Assert.Equal(2,f.Market.CaptureReadCut().Revision);Assert.True(f.Api.Api.TryGetOnTheRunFuturesContract("ES",out _));
  await f.Bootstrap.StartAfterOriginalPublicationAsync(f.Input,f.Publication,default);Assert.Same(receipt,f.Bootstrap.Receipt);Assert.Equal(2,f.Market.CaptureReadCut().Revision);work.CompleteAfterDurableEffectsRegistered();
 }
 [Fact]public async Task Bootstrap_before_genuine_publication_is_rejected_and_cannot_create_receipt()
 {
  await using var f=new Fixture();await Assert.ThrowsAsync<InvalidDataException>(()=>f.Bootstrap.StartAfterOriginalPublicationAsync(f.Input,f.Publication,default).AsTask());Assert.Null(f.Bootstrap.Receipt);Assert.Empty(f.Market.CaptureReadCut().Values);
 }
 [Fact]public async Task Original_quote_still_obeys_normal_age_policy_with_no_receipt_on_failure()
 {
  await using var f=new Fixture(TimeSpan.FromTicks(1));var work=f.Barrier.BeginFrame(f.Clock.Identity,1);using var scope=f.Clock.EnterReplayFrame(f.Clock.Identity.RunId,f.Clock.WorkerGenerationId,work.FrameId);
  await f.Market.DispatchAsync(f.TradePublication,f.Clock.Identity,work,default);await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>f.Bootstrap.StartAfterOriginalPublicationAsync(f.Input,f.TradePublication,default).AsTask());Assert.Null(f.Bootstrap.Receipt);work.CompleteAfterDurableEffectsRegistered();
 }
 [Fact]public async Task Actual_first_native_trade_through_normal_assembler_and_capture_retains_every_expected_guard_field()
 {
  await using var f=new Fixture();var work=f.Barrier.BeginFrame(f.Clock.Identity,1);using var scope=f.Clock.EnterReplayFrame(f.Clock.Identity.RunId,f.Clock.WorkerGenerationId,work.FrameId);
  var consumer=Substitute.For<IEsDailyOrderedSourceConsumer>();GenerateFuturesItiSignalCommand? source=null;
  consumer.ConsumeAsync(Arg.Any<IReadOnlyList<GenerateFuturesItiSignalCommand>>(),Arg.Any<CancellationToken>()).Returns(call=>{source=Assert.Single(call.Arg<IReadOnlyList<GenerateFuturesItiSignalCommand>>());return ValueTask.CompletedTask;});
  var context=Substitute.For<IFuturesItiSignalRealtimeContext>();context.MarketDataApi.Returns(f.Api.Api);context.BusinessClock.Returns(f.Clock);context.EsDailySourceConsumer.Returns(consumer);
  var producer=new NativeJournalOriginalCommandProducer(context,consumer,f.Clock,"ES20261218",new(2026,11,4),f.Clock.WorkerGenerationId,4);
  await using var materials=new NativeJournalMaterialPublisher(f.Clock,64,1048576);await materials.StartAsync();var publisher=new NativeJournalPublicationPublisher(materials,producer,new NativeJournalActorRegistry());
  using var pool=new TickQuoteBufferPool([(1,4)]);var router=new TickLiveRouter(materials);router.Activate("ES20261218");
  using var assembler=new ReplayFuturesPublicationSink(f.Clock,f.Barrier,new(2026,11,4),new("GLBX.MDP3",new(2026,11,4),1,10252,"ES20261218",AssetTypeId.Futures),publisher,pool,router,()=>true);
  foreach(var p in new[]{f.Publication,f.TradePublication}){await f.Market.DispatchAsync(p,f.Clock.Identity,work,default);await f.Bootstrap.StartAfterOriginalPublicationAsync(f.Input,p,default);await assembler.DispatchAsync(p,f.Clock.Identity,work,default);}
  Assert.NotNull(source);Assert.True(source.MorningObservation!.ContractVerified,"ContractVerified");Assert.True(source.MorningObservation.TradeUsable,"TradeUsable");Assert.Equal(f.Input.EventNs,source.MorningObservation.EventTimestampNanoseconds);Assert.Equal(1,source.SourceCursor!.Ordinal);Assert.Equal(1,source.SourceCursor.SourceSequence);Assert.Equal(source.SourceCursor.EventAtUtc,source.Timestamp);Assert.Equal(5953.75m,(decimal)source.FuturesPrice);Assert.Equal(10,source.MorningObservation.Size);Assert.Equal("ES20261218",source.ContractId);Assert.Equal(new DateOnly(2026,11,4),source.ValueDate);work.CompleteAfterDurableEffectsRegistered();
 }
}
