using System.Collections.Immutable;
using System.Buffers.Binary;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNativeFeedDriver.UnitTests;
public sealed class NativeDriverTests
{
 [Fact] public async Task Actual_shared_dispatcher_keeps_original_ordinal_separate_from_native_ack_sequence()
 {
  var f=new Fixture();var result=await f.Driver.RunComponentAsync([f.Input(1408)],f.Start.AddSeconds(2));
  Assert.Equal(new ulong[]{1},f.Native.Acknowledged);var row=Assert.Single(result.Frames);
  Assert.Equal(1408UL,row.OriginalRawOrdinal);Assert.Equal(1UL,row.AssignedNativeSequence);Assert.Equal(900U,row.OriginalProviderSequence);
  Assert.Equal(1UL,result.LastAcknowledgedNativeSequence);Assert.False(result.FullFeedIntegrationAccepted);Assert.Equal("NotObserved",result.FinancialMutationProof);
  Assert.Equal(1408L,Assert.Single(f.Owner.Inputs).SourceOrdinal);Assert.True(f.Native.Stopped);
 }
 [Fact] public async Task Actual_causal_barrier_blocks_ack_until_registered_descendant_really_finishes()
 {
  var f=new Fixture();ReplayCausalBarrier.Work? child=null;var seen=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  f.Owner.Body=(input,pub,g,frame,ct)=>{child=frame.RegisterChild(g);seen.SetResult();return ValueTask.CompletedTask;};
  var run=f.Driver.RunComponentAsync([f.Input(41)],f.Start.AddSeconds(2));await seen.Task.WaitAsync(TimeSpan.FromSeconds(2));
  Assert.Empty(f.Native.Acknowledged);Assert.False(run.IsCompleted);child!.CompleteAfterDurableEffectsRegistered();
  await run;Assert.Equal(new ulong[]{1},f.Native.Acknowledged);
 }
 [Fact] public async Task Throwing_normal_publication_owner_never_acknowledges_native_pending_frame()
 {
  var f=new Fixture();f.Owner.Body=(_,_,_,_,_)=>throw new InvalidOperationException("original-publication-failure");
  var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2)));
  Assert.Contains("original-publication-failure",error.Message);Assert.Empty(f.Native.Acknowledged);Assert.True(f.Native.Stopped);
 }
 [Fact] public async Task A_later_invalid_raw_identity_is_rejected_before_any_native_apply()
 {
  var f=new Fixture();var bad=f.Input(2);bad=bad with{SourceOrdinal=99};
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Driver.RunComponentAsync([f.Input(1),bad],f.Start.AddSeconds(3)));Assert.Equal(0,f.Native.Applied);
 }
 [Fact] public async Task Foreign_original_order_is_rejected_without_resequencing_source_facts()
 {
  var f=new Fixture();await Assert.ThrowsAsync<InvalidDataException>(()=>f.Driver.RunComponentAsync([f.Input(2),f.Input(1)],f.Start.AddSeconds(3)));Assert.Equal(0,f.Native.Applied);
 }
 [Fact] public async Task Native_retry_claim_is_not_treated_as_a_new_genuine_frame()
 {
  var f=new Fixture();f.Native.AlreadyCommitted=true;await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2)));Assert.Empty(f.Native.Acknowledged);
 }
 [Fact] public async Task Driver_is_single_use_and_does_not_replay_after_success()
 {
  var f=new Fixture();await f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2));
  await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2)));Assert.Equal(1,f.Native.Applied);
 }
 [Fact]public async Task Equal_time_business_timer_waits_for_actual_source_descendants_and_native_ack()
 {
  var f=new Fixture();var order=new List<string>();ReplayCausalBarrier.Work? child=null;var seen=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  using var timer=f.Clock.CreateTimer(_=>order.Add("timer"),null,TimeSpan.Zero,Timeout.InfiniteTimeSpan);
  f.Owner.Body=(input,pub,g,frame,ct)=>{order.Add("source");child=frame.RegisterChild(g);seen.SetResult();return ValueTask.CompletedTask;};
  var run=f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2));await seen.Task.WaitAsync(TimeSpan.FromSeconds(2));Assert.Equal(new[]{"source"},order);Assert.Empty(f.Native.Acknowledged);
  child!.CompleteAfterDurableEffectsRegistered();await run;Assert.Equal(new[]{"source","timer"},order);Assert.Equal(new ulong[]{1},f.Native.Acknowledged);
 }
 [Fact]public async Task Physical_timeout_keeps_late_application_work_visible_and_never_acknowledges_it()
 {
  var f=new Fixture(200);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);f.Owner.Body=(_,_,_,_,_)=>new ValueTask(release.Task);
  var run=f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2));await Assert.ThrowsAsync<TimeoutException>(()=>run);
  Assert.Equal(1,f.Driver.PendingApplicationWorkCount);Assert.False(await f.Driver.JoinOutstandingAsync());Assert.True(f.Native.Stopped);Assert.Empty(f.Native.Acknowledged);
  release.SetResult();Assert.True(await f.Driver.JoinOutstandingAsync());Assert.Equal(0,f.Driver.PendingApplicationWorkCount);Assert.True(run.IsFaulted);Assert.Empty(f.Native.Acknowledged);
 }
 [Fact]public async Task Cleanup_failure_keeps_the_original_source_error()
 {
  var f=new Fixture();f.Native.StopThrows=true;f.Owner.Body=(_,_,_,_,_)=>throw new InvalidOperationException("source-failure");
  var error=await Assert.ThrowsAsync<AggregateException>(()=>f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(2)));
  Assert.Contains(error.InnerExceptions,e=>e.Message=="source-failure");Assert.Contains(error.InnerExceptions,e=>e.Message=="stop-failure");Assert.Empty(f.Native.Acknowledged);
 }
 [Fact]public async Task Failed_initial_preparation_cannot_be_bypassed_by_business_admission()
 {
  var f=new Fixture();var bad=f.Input(1) with{SourceOrdinal=99};
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Driver.PrimeInitializationComponentAsync([bad],f.Start.AddSeconds(1)));
  var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Driver.RunComponentAsync([f.Input(2)],f.Start.AddSeconds(2)));
  Assert.Contains("INITIALIZATION_NOT_SUCCESSFULLY_JOINED",error.Message);
  Assert.Equal(0,f.Native.Applied);Assert.Empty(f.Native.Acknowledged);Assert.Empty(f.Owner.Inputs);
 }
 [Fact]public async Task Actual_async_business_scheduler_must_finish_before_the_next_source_is_applied()
 {
  var f=new Fixture();var registry=new ReplayCausalWorkRegistry(f.Clock,f.Barrier);using var scheduler=new ReplayBusinessScheduler(f.Clock,f.Barrier,registry);f.Driver.BindBusinessScheduler(scheduler);
  var seen=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  using var registration=scheduler.Schedule("ActualNormalSourcePreparation",TimeSpan.Zero,Timeout.InfiniteTimeSpan,async _=>{seen.SetResult();await release.Task;});
  var second=f.Input(2);var raw=second.Payload;raw.AvailableNs+=1_000_000_000;second=second with{AvailabilityNs=raw.AvailableNs,Payload=raw};
  var run=f.Driver.RunComponentAsync([f.Input(1),second],f.Start.AddSeconds(2));await seen.Task.WaitAsync(TimeSpan.FromSeconds(2));
  Assert.Equal(1,f.Native.Applied);Assert.False(run.IsCompleted);Assert.Equal(1,f.Driver.PendingBusinessTimerWorkCount);release.SetResult();await run;
  Assert.Equal(2,f.Native.Applied);Assert.Equal(0,f.Driver.PendingBusinessTimerWorkCount);
 }
 [Fact]public async Task Timed_out_async_timer_remains_joinable_without_converting_the_failed_run_to_success()
 {
  var f=new Fixture(200);var registry=new ReplayCausalWorkRegistry(f.Clock,f.Barrier);using var scheduler=new ReplayBusinessScheduler(f.Clock,f.Barrier,registry);f.Driver.BindBusinessScheduler(scheduler);
  var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);using var registration=scheduler.Schedule("ActualNormalColdReceiptOwner",TimeSpan.Zero,Timeout.InfiniteTimeSpan,async _=>await release.Task);
  var run=f.Driver.RunComponentAsync([f.Input(1)],f.Start.AddSeconds(1));await Assert.ThrowsAsync<TimeoutException>(()=>run);
  Assert.Equal(1,f.Driver.PendingBusinessTimerWorkCount);Assert.False(await f.Driver.JoinOutstandingAsync());release.SetResult();Assert.True(await f.Driver.JoinOutstandingAsync());Assert.True(run.IsFaulted);
 }
 sealed class Fixture
 {
  public readonly DateTimeOffset Start=new(2026,11,4,14,30,0,TimeSpan.Zero);
  public readonly ReplayGeneration Generation=new(Guid.NewGuid(),1);public readonly ReplayTimeProvider Clock;public readonly ReplayCausalBarrier Barrier;
  public readonly FakeNative Native;public readonly PublicationOwner Owner=new();public readonly NativeCausalFeedDriver Driver;
  public Fixture(int stall=2000){Clock=new(Start,Generation,32);Barrier=new(Generation,32);Native=new(Clock.WorkerGenerationId);var limits=new EsDailyCanonicalLimits(128,1048576,100000);Driver=new(new("ES.MBP10",1,1234,1,"ES20261218",new(2026,11,4),250000000,PhysicalStallMilliseconds:stall),Clock,Barrier,Native,Owner,SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,limits),limits);}
  public ReplayScheduledInput<ReplayMarketFrame> Input(ulong ordinal){var ns=(Start.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;var raw=new ReplayMarketFrame{Source=1,Ordinal=ordinal,AvailableNs=ns,EventNs=ns-200,ReceiveNs=ns-100,Instrument=1234,Publisher=1,ProviderSequence=900,Schema=2,Price=6000000000000,TradeSize=1,Presence=4};return new(ns,raw.EventNs,raw.ReceiveNs,"ES.MBP10",checked((long)ordinal),ReplayInputPriority.MarketData,raw);}
 }
 sealed class PublicationOwner:INativeFeedPublicationOwner
 {
  public readonly List<ReplayScheduledInput<ReplayMarketFrame>> Inputs=[];
  public Func<ReplayScheduledInput<ReplayMarketFrame>,LivePublication,ReplayGeneration,ReplayCausalBarrier.Work,CancellationToken,ValueTask>? Body;
  public ValueTask DispatchAsync(ReplayScheduledInput<ReplayMarketFrame> input,LivePublication publication,ReplayGeneration generation,ReplayCausalBarrier.Work frame,CancellationToken token){Inputs.Add(input);return Body?.Invoke(input,publication,generation,frame,token)??ValueTask.CompletedTask;}
 }
 sealed class FakeNative(Guid generation):IReplayMarketEpoch
 {
  public Guid Generation=>generation;public bool Stopped;public bool AlreadyCommitted;public bool StopThrows;public int Applied;public readonly List<ulong> Acknowledged=[];DateTimeOffset clock;
  public void Register(uint i,ushort p,string c,long t,bool v)=>throw new InvalidOperationException("Driver may not fabricate definition registration");
  public void RegisterSource(uint s,ReadOnlySpan<uint> i)=>throw new InvalidOperationException("Driver may not fabricate source membership");
  public void CompleteWarmup(uint i)=>throw new InvalidOperationException("No warmup proof supplied");
  public void AdvanceClock(DateTimeOffset utc)=>clock=utc;
  public unsafe ReplayPublications Apply(ReplayMarketFrame frame){Applied++;if(AlreadyCommitted)return new(0,true,default,default);var bytes=Generation.ToByteArray();var value=new LivePublication{Size=656,Source=new(){Size=128,Kind=2,Lane=MarketDataLane.FuturesGlbx,Instrument=frame.Instrument,GenerationLow=BinaryPrimitives.ReadUInt64LittleEndian(bytes),GenerationHigh=BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8))}};value.Fields[63]=clock.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks;return new(1,false,value,default);}
  public void Acknowledge(ulong sequence)=>Acknowledged.Add(sequence);public void StopAdmission(){Stopped=true;if(StopThrows)throw new InvalidOperationException("stop-failure");}public void Dispose(){}
 }
}
