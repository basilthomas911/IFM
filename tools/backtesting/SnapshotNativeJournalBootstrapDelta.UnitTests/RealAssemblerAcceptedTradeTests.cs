using System.Text.Json;
using System.Runtime.InteropServices;
using NSubstitute;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNativeJournalProducer;
using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
public sealed class RealAssemblerAcceptedTradeTests
{
 sealed class End:IReplayPublicationSink{public ValueTask DispatchAsync(LivePublication p,ReplayGeneration g,ReplayCausalBarrier.Work f,CancellationToken t)=>ValueTask.CompletedTask;}
 sealed class Native(Guid generation):IReplayMarketEpoch
 {
  public Guid Generation=>generation;public ReplayPublications Publications;public int Acks;
  public ReplayPublications Apply(ReplayMarketFrame f)=>Publications;public void Acknowledge(ulong s)=>Acks++;
  public void Register(uint a,ushort b,string c,long d,bool e){}public void RegisterSource(uint a,ReadOnlySpan<uint> b){}public void AdvanceClock(DateTimeOffset a){}public void CompleteWarmup(uint a){}public void StopAdmission(){}public void Dispose(){}
 }
 sealed class Writer(NativeJournalBinding binding):IOriginalNativeJournalWriter
 {
  public int Writes;
  public ValueTask<IReadOnlyList<EsDailyCommittedExitFrame>> AppendAndLocateAsync(ReplayMarketFrame input,IReadOnlyList<GenerateFuturesItiSignalCommand> commands,CancellationToken t)
  {Writes++;return ValueTask.FromResult<IReadOnlyList<EsDailyCommittedExitFrame>>(commands.Select(c=>new EsDailyCommittedExitFrame(binding.Session,binding.JournalEpoch,new(Writes,input.EventNs,(decimal)c.FuturesPrice,c.MorningObservation!.Size,false,1,false,-1){OriginalNativeEpoch=c.SourceCursor!.Epoch,OriginalNativeOrdinal=c.SourceCursor.Ordinal,OriginalNativeObservationId=c.CommandId},Guid.NewGuid(),Writes+1)).ToArray());}
 }
 static LivePublication Publication(JsonElement p)=>MemoryMarshal.Read<LivePublication>(Convert.FromBase64String(p.GetProperty("Base64").GetString()!));
 [Fact]public async Task Genuine_retained_unchanged_price_trade_runs_normal_assembler_capture_bridge_and_commit_before_ACK()
 {
  using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"first-original-native-publication.json")));var j=doc.RootElement;var first=Publication(j.GetProperty("Publication"));var clock=new ReplayTimeProvider(first.ObservedAtUtc,new(j.GetProperty("RunId").GetGuid(),1),64);var barrier=new ReplayCausalBarrier(clock.Identity,64);var day=new DateOnly(2026,11,4);
  using var market=new ReplayMarketState(clock,barrier,day,[new("ES20261218",10252,1,MarketDataLane.FuturesGlbx)],new End());var native=new Native(clock.WorkerGenerationId);
  var binding=new NativeJournalBinding(clock.Identity.RunId,1,clock.WorkerGenerationId,clock.WorkerGenerationId,new(clock.Identity.RunId,day,"ES20261218","RawWithInitialBarCalibration.v1"),Guid.NewGuid(),1,10252,1,0,0,4,1);var writer=new Writer(binding);var bridge=new ObservedNativeJournalEpoch(native,clock,binding,writer);
  var admissions=new DatasetWorkerAdmissionRegistry();var admission=new DatasetWorkerAdmission("GLBX.MDP3",day,clock.Identity.RunId,clock.WorkerGenerationId,1);admissions.Admit(admission);
  var definition=new FuturesContractV3ReadModel{ContractId="ES20261218",Symbol="ES",Currency="USD",Dataset="GLBX.MDP3",MultiplierValue=50,TickSize=.25m,SchemaVersion=1,EvidenceId="ControlledDefinitionComponent",LastTradeDate=new(2026,12,18),OnTheRun=true};await using var api=new NativeJournalReadonlyApi(definition,10252,market,clock,TimeSpan.FromSeconds(5),Environment.ProcessId,()=>true,admissions,admission);var bootstrap=new NativeJournalMarketBootstrap(api,market,"ES20261218",day);
  var context=Substitute.For<IFuturesItiSignalRealtimeContext>();context.MarketDataApi.Returns(api.Api);context.BusinessClock.Returns(clock);context.EsDailySourceConsumer.Returns(bridge);var producer=new NativeJournalOriginalCommandProducer(context,bridge,clock,"ES20261218",day,clock.WorkerGenerationId,4);
  await using var material=new NativeJournalMaterialPublisher(clock,64,1048576);await material.StartAsync();var publisher=new NativeJournalPublicationPublisher(material,producer,new NativeJournalActorRegistry());using var pool=new TickQuoteBufferPool([(1,4)]);var router=new TickLiveRouter(material);router.Activate("ES20261218");using var assembler=new ReplayFuturesPublicationSink(clock,barrier,day,new("GLBX.MDP3",day,1,10252,"ES20261218",AssetTypeId.Futures),publisher,pool,router,()=>true);
  for(var index=1;index<=2;index++){
   var f=index==1?j.GetProperty("Frame"):j.GetProperty("SecondOriginal").GetProperty("Frame");var input=JsonSerializer.Deserialize<ReplayMarketFrame>(f.GetRawText(),new JsonSerializerOptions{IncludeFields=true});var pubs=index==1?new[]{Publication(j.GetProperty("Publication")),Publication(j.GetProperty("TradePublication"))}:j.GetProperty("SecondOriginal").GetProperty("Publications").EnumerateArray().Select(Publication).ToArray();
   clock.AdvanceClockTo(pubs[0].ObservedAtUtc);var work=barrier.BeginFrame(clock.Identity,index);using var scope=clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,work.FrameId);native.Publications=new(2,false,pubs[0],pubs[1]);bridge.Apply(input);
   Assert.Throws<InvalidDataException>(()=>bridge.Acknowledge((ulong)index));Assert.Equal(index-1,native.Acks);
   foreach(var p in pubs){await market.DispatchAsync(p,clock.Identity,work,default);await bootstrap.StartAfterOriginalPublicationAsync(new(input.AvailableNs,input.EventNs,input.ReceiveNs,"GLBX.MDP3",(long)input.Ordinal,ReplayInputPriority.MarketData,input),p,default);await assembler.DispatchAsync(p,clock.Identity,work,default);}
   Assert.Equal(index,writer.Writes);bridge.Acknowledge((ulong)index);Assert.Equal(index,native.Acks);work.CompleteAfterDurableEffectsRegistered();
  }
  Assert.Equal(2,producer.Receipts.Length);Assert.Equal(2,bridge.Acknowledged.Length);Assert.Equal(2,Assert.Single(bridge.Acknowledged[1].OriginalAssociations).NativeOrdinal);Assert.Equal(2U,Publication(j.GetProperty("SecondOriginal").GetProperty("Publications")[1]).Update);
 }
}
