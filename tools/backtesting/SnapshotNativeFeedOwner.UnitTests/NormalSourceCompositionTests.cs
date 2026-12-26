using System.Buffers.Binary;
using System.Text.Json;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using Ifm.SnapshotNativeFeedDriver;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNativeFeedOwner.UnitTests;
public sealed class NormalSourceCompositionTests
{
 [Fact]public async Task Source_family_initialization_retains_and_awaits_the_exact_real_primer_receipt_once()
 {
  using var f=new Fixture();var hook=new ControlledSourceLifecycle{Pause=true};f.Normal.BindSourceLifecycle(hook);
  var start=f.Clock.GetUtcNow().AddSeconds(1);var primer=await f.Driver.PrimeInitializationComponentAsync([f.Input(1,f.Clock.GetUtcNow())],start);
  await f.Normal.InitializeNormalSourceAsync(default);var pending=f.Normal.InitializeSourceOwnersAsync(primer,default);
  Assert.Same(primer,hook.Primer);Assert.False(pending.IsCompleted);Assert.Equal(new ulong[]{1},f.Native.Acks);
  hook.Release.SetResult();await pending;
  await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Normal.InitializeSourceOwnersAsync(primer,default));
  Assert.Throws<InvalidOperationException>(()=>f.Normal.BindSourceLifecycle(new ControlledSourceLifecycle()));
 }
 [Fact]public async Task Source_family_cleanup_error_does_not_skip_other_real_owned_api_cleanup()
 {
  using var f=new Fixture();var hook=new ControlledSourceLifecycle{FailDispose=true};f.Normal.BindSourceLifecycle(hook);
  var start=f.Clock.GetUtcNow().AddSeconds(1);var primer=await f.Driver.PrimeInitializationComponentAsync([f.Input(1,f.Clock.GetUtcNow())],start);
  await f.Normal.InitializeNormalSourceAsync(default);await f.Normal.InitializeSourceOwnersAsync(primer,default);
  var failure=await Assert.ThrowsAsync<AggregateException>(()=>f.Normal.DisposeAsync().AsTask());
  Assert.Contains(failure.InnerExceptions,e=>e.Message=="controlled source cleanup failure");Assert.False(f.Normal.Application.IsTickDataStreamActive(f.Request.Source.Contract));
 }
 sealed class ControlledSourceLifecycle:INativeFeedSourceLifecycle
 {
  public bool Pause,FailDispose;public NativeFeedPreparationReceipt? Primer;public readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
  public Task InitializeSourcesAsync(NativeFeedPreparationReceipt primer,CancellationToken token){Primer=primer;return Pause?Release.Task:Task.CompletedTask;}
  public ValueTask DisposeAsync()=>FailDispose?ValueTask.FromException(new IOException("controlled source cleanup failure")):ValueTask.CompletedTask;
 }
 [Fact]public async Task Normal_typed_api_uses_the_same_native_view_and_existing_original_seed_reader_without_financial_host_capability()
 {
  using var f=new Fixture();var path=Path.Combine(Path.GetTempPath(),"ifm-owned-seed-"+Guid.NewGuid().ToString("N")+".jsonl");
  try
  {
   var at=f.Clock.GetUtcNow();var original=new string('a',64);var r=f.Request.Source;
   var rows=Enumerable.Range(0,1600).Select(i=>JsonSerializer.Serialize(new{Version=1,Dataset="GLBX.MDP3",SourceSha256=original,Ordinal=i+1,
    Json=JsonSerializer.Serialize(new{hd=new{rtype=33,publisher_id=r.Publisher,instrument_id=r.Instrument,ts_event=((at.AddMinutes(i-1600).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100).ToString()},
     open="6000000000000",high="6001000000000",low="5999000000000",close="6000250000000",volume="17"})}));
   var bytes=System.Text.Encoding.UTF8.GetBytes(string.Join('\n',rows)+"\n");await File.WriteAllBytesAsync(path,bytes);
   var archive=await ReplayWarmupBarArchive.OpenAsync(new("GLBX.MDP3",original,path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)),r.Contract,f.Request.ProviderSymbol,r.Instrument,r.Publisher,at.AddMinutes(-1600),at,MinimumPriceIncrementNanounits:r.TickNanounits),f.Clock,default);
   var source=new ReplaySeedHostServices(f.Clock,[archive],new CmeFuturesMarketSessionCalendar());var host=new NativeReadOnlySeedHost(source,f.Clock);
   var api=f.Normal.BindReadOnlyHistory(host);Assert.Throws<InvalidOperationException>(()=>f.Normal.BindReadOnlyHistory(host));
   var start=at.AddSeconds(1);await f.Driver.PrimeInitializationComponentAsync([f.Input(1,at)],start);await f.Normal.InitializeNormalSourceAsync(default);
   Assert.True(api.GetFuturesMarketHealth(r.Contract).Running);
   var seeds=await api.ReadEmaSeedBarsAsync(r.Contract,TimeFrameType.FiveMinutes,200);Assert.Equal(200,seeds.Length);
   Assert.All(seeds,b=>{Assert.Equal(6000.25m,b.Close);Assert.Equal(r.Contract,b.ContractId);Assert.True(b.IntervalEndUtc<=f.Clock.GetUtcNow());});
   Assert.Equal(48,(await api.ReadIndicatorSeedBarsAsync(r.Contract,TimeFrameType.FiveMinutes)).Length);
   await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>api.ReadTradeFeedRecoveryAsync(r.ValueDate));
   var foreign=new ReplayTimeProvider(at,new(Guid.NewGuid(),1));Assert.Throws<InvalidDataException>(()=>new NativeReadOnlySeedHost(source,foreign));
  }
  finally{File.Delete(path);}
 }
 [Fact]public async Task Genuine_same_primer_view_supplies_actual_normal_api_health_and_admission_epoch()
 {
  using var f=new Fixture();var start=f.Clock.GetUtcNow().AddSeconds(1);
  var prepared=await f.Driver.PrimeInitializationComponentAsync([f.Input(1,f.Clock.GetUtcNow())],start);
  Assert.Empty(f.Observed.Items);Assert.Equal(2,prepared.ActualInitialPublications);
  await f.Normal.InitializeNormalSourceAsync(default);
  var initial=Assert.Single(f.Observed.Items);Assert.True(initial.HealthObserved);Assert.True(initial.Health.Running);Assert.True(initial.Health.Healthy);
  Assert.Equal(f.Generation,initial.Generation);Assert.Null(initial.CurrentPrice);
  await f.Driver.RunComponentAsync([f.Input(1408,start)],start.AddSeconds(1));
  Assert.Contains(f.Observed.Items,x=>x.CurrentPrice is not null&&!x.HealthObserved&&x.Generation==f.Generation&&x.SourceVersion=="ReplayFuturesAdmission.NativeEpochMapping.v1");
  Assert.All(f.Observed.Items.Where(x=>x.HealthObserved),x=>{Assert.Equal(f.Generation,x.Health.Generation);Assert.Equal(x.Health.ObservedAtUtc,x.ObservedAtUtc);Assert.Equal(x.ObservedAtUtc,x.AvailableAtUtc);Assert.NotNull(x.OriginalPayloadSha256);});
  Assert.Equal(new ulong[]{1,2},f.Native.Acks);Assert.Throws<InvalidOperationException>(()=>f.Driver.BorrowMarketForReadOnlyComposition());
 }
 [Fact]public void Actual_unstarted_api_is_observed_unhealthy_instead_of_invented_healthy()
 {using var f=new Fixture();f.Normal.PublishActualHealth();var observed=Assert.Single(f.Observed.Items);Assert.True(observed.HealthObserved);Assert.False(observed.Health.Running);Assert.False(observed.Health.Healthy);Assert.Equal(f.Generation,observed.Generation);}
 [Fact]public void Quote_age_cannot_use_an_unbound_convenience_default()
 {using var f=new Fixture();var error=Assert.Throws<InvalidDataException>(()=>f.CreateNormal(TimeSpan.FromSeconds(6)));Assert.Contains("PUBLISHED_QUOTE_AGE_IDENTITY",error.Message);Assert.Empty(f.Observed.Items);}
 [Fact]public async Task Declared_callback_bound_rejects_before_the_next_normal_job_effect()
 {
  using var f=new Fixture();var start=f.Clock.GetUtcNow().AddSeconds(1);await f.Driver.PrimeInitializationComponentAsync([f.Input(1,f.Clock.GetUtcNow())],start);await f.Normal.InitializeNormalSourceAsync(default);
  var bounded=new BoundedNativeBusinessSchedules(f.Normal.BusinessScheduler,f.Clock,1);var effects=0;
  using var first=bounded.Schedule("GenuineOwnerOne",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>{effects++;return ValueTask.CompletedTask;});
  using var second=bounded.Schedule("GenuineOwnerTwo",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>{effects++;return ValueTask.CompletedTask;});
  var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Driver.RunComponentAsync([f.Input(1408,start)],start.AddSeconds(1)));
  Assert.Contains("FRAME_CALLBACK_BOUND",error.Message);Assert.Equal(1,effects);
 }
 [Fact]public void Retired_admission_never_emits_replacement_health_under_the_old_source_epoch()
 {using var f=new Fixture();f.Admissions.Close("GLBX.MDP3",f.Request.NativeEpoch);Assert.Throws<InvalidDataException>(()=>f.Normal.PublishActualHealth());Assert.Empty(f.Observed.Items);}
 [Fact]public async Task Missing_health_recording_receipt_does_not_gate_actual_normal_source_initialization()
 {using var f=new Fixture();var start=f.Clock.GetUtcNow().AddSeconds(1);await f.Driver.PrimeInitializationComponentAsync([f.Input(1,f.Clock.GetUtcNow())],start);
  f.Observed.Throw=true;await f.Normal.InitializeNormalSourceAsync(default);Assert.True(f.Normal.Application.IsTickDataStreamActive(f.Request.Source.Contract));Assert.Equal(1,f.Normal.HealthObservationFailures);Assert.Empty(f.Observed.Items);
  for(var i=0;i<100;i++)f.Normal.PublishActualHealth();Assert.Equal(101,f.Normal.HealthObservationFailures);Assert.Equal(64,f.Normal.HealthDiagnostics.Length);Assert.All(f.Normal.HealthDiagnostics,x=>Assert.Contains("HEALTH_OBSERVATION_UNAVAILABLE",x));}
 sealed class Fixture:IDisposable
 {
  readonly OwnedNativeGuardsTests.Fixture owner=new();readonly TickQuoteBufferPool pool=new([(1,4)]);
  public NativeFeedOwnedRequest Request=>owner.Request;public ReplayTimeProvider Clock=>owner.Clock;
  public readonly NativeCausalFeedDriver Driver;public readonly ControlledNative Native;public readonly NativeFeedNormalSourceComposition Normal;
  public readonly Func<TimeSpan,NativeFeedNormalSourceComposition> CreateNormal;
  public readonly DatasetWorkerAdmissionRegistry Admissions=new();public readonly Observer Observed=new();public readonly string Generation;
  public Fixture()
  {
   var registry=new ReplayCausalWorkRegistry(Clock,owner.Barrier);Native=new(Clock);var limits=new EsDailyCanonicalLimits(128,1048576,100000);var forward=new Forwarder();
   Driver=new(Request.Source,Clock,owner.Barrier,Native,forward,SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,limits),limits,registry);
   var admission=new DatasetWorkerAdmission("GLBX.MDP3",Request.Source.ValueDate,Request.RunId,Request.NativeEpoch,17);Admissions.Admit(admission);
   Generation=$"GLBX.MDP3|{Request.RunId:N}|{Request.NativeEpoch:N}|17";
   var model=new FuturesContractV3ReadModel{ContractId=Request.Source.Contract,Symbol="ES",Dataset="GLBX.MDP3",Currency="USD",Multiplier="50",MultiplierValue=50,TickSize=.25m,SchemaVersion=1,EvidenceId="Controlled source metadata; not native-definition qualification"};
   var publisher=Substitute.For<ITickAggregationEventPublisher>();publisher.IsRunning.Returns(true);
   var live=Substitute.For<ITickLiveEventPublisher>();var router=new TickLiveRouter(live);
   var context=new NativeFeedSourceCompositionContext(Request,model,Driver.BorrowMarketForReadOnlyComposition(),Clock,owner.Barrier,registry,new StackProcessIdentity(12345,1,@"C:\controlled-component-native.exe"),()=>true);
   CreateNormal=age=>new(context,Admissions,admission,publisher,pool,router,Observed,age,()=>owner.Owner.RequireAdmission());
   Normal=CreateNormal(TimeSpan.FromSeconds(5));
   Driver.BindBusinessScheduler(Normal.BusinessScheduler);
   forward.Target=Normal.Publications;
  }
  public ReplayScheduledInput<ReplayMarketFrame> Input(ulong ordinal,DateTimeOffset at)
  {var ns=(at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;var raw=new ReplayMarketFrame{Source=1,Ordinal=ordinal,AvailableNs=ns,EventNs=ns-200,ReceiveNs=ns-100,Instrument=1234,Publisher=1,ProviderSequence=77,Schema=2,Presence=3,Action=(byte)'T',Price=6000000000000,TradeSize=2};return new(ns,raw.EventNs,raw.ReceiveNs,"ES.MBP10",(long)ordinal,ReplayInputPriority.MarketData,raw);}
  public void Dispose(){Normal.DisposeAsync().AsTask().GetAwaiter().GetResult();pool.Dispose();owner.Dispose();}
 }
 sealed class Forwarder:INativeFeedPublicationOwner
 {public NativeReplayMarketPublicationAdapter? Target;public ValueTask DispatchAsync(ReplayScheduledInput<ReplayMarketFrame> input,LivePublication value,ReplayGeneration generation,ReplayCausalBarrier.Work root,CancellationToken token)=>Target!.DispatchAsync(input,value,generation,root,token);}
 sealed class Observer:IFuturesMarketSourceObserver{public readonly List<FuturesMarketSourceObservation> Items=[];public bool Throw;public void Observe(FuturesMarketSourceObservation value){if(Throw)throw new InvalidOperationException("Controlled observer recording failure");Items.Add(value);}}
 sealed class ControlledNative(ReplayTimeProvider clock):IReplayMarketEpoch
 {
  public Guid Generation=>clock.WorkerGenerationId;public readonly List<ulong>Acks=[];
  public void Register(uint i,ushort p,string c,long t,bool v)=>throw new NotSupportedException();public void RegisterSource(uint s,ReadOnlySpan<uint> i)=>throw new NotSupportedException();
  public void CompleteWarmup(uint i){}public void AdvanceClock(DateTimeOffset at){}public void StopAdmission(){}public void Dispose(){}public void Acknowledge(ulong seq)=>Acks.Add(seq);
  public unsafe ReplayPublications Apply(ReplayMarketFrame raw)
  {
   if(raw.Warmup==1)return new(0,false,default,default);
   var gen=Generation.ToByteArray();var p=new LivePublication{Size=656,Flags=15,Update=3,Source=new(){Size=128,Kind=2,Lane=MarketDataLane.FuturesGlbx,Instrument=raw.Instrument,GenerationLow=BinaryPrimitives.ReadUInt64LittleEndian(gen),GenerationHigh=BinaryPrimitives.ReadUInt64LittleEndian(gen.AsSpan(8))}};
   var ticks=clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks;p.Fields[0]=20261104;p.Fields[1]=77;p.Fields[2]=ticks-2;p.Fields[3]=ticks-1;p.Fields[4]=ticks;p.Fields[5]=1;
   p.Fields[6]=5999750000000;p.Fields[7]=4;p.Fields[8]=1;p.Fields[9]=1;p.Fields[10]=6000250000000;p.Fields[11]=5;p.Fields[12]=1;
   p.Fields[14]=77;p.Fields[15]=ticks-2;p.Fields[16]=ticks-1;p.Fields[17]=6000000000000;p.Fields[18]=2;p.Fields[22]=(long)p.Source.GenerationLow;p.Fields[23]=(long)p.Source.GenerationHigh;p.Fields[24]=2007;p.Fields[25]=20261104;p.Fields[26]=6000000000000;p.Fields[27]=6000000000000;p.Fields[28]=6000000000000;p.Fields[29]=2;p.Fields[63]=ticks;
   p.Source.Fields[0]=77;p.Source.Fields[1]=raw.EventNs;p.Source.Fields[2]=raw.ReceiveNs;p.Source.Fields[4]=1;p.Source.Fields[5]=6000000000000;p.Source.Fields[6]=2;p.Source.Fields[7]=(byte)'T';return new(2,false,p,p);
  }
 }
}
