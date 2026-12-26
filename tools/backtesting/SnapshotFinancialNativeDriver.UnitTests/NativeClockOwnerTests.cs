using Ifm.SnapshotFinancialNativeDriver;
public sealed partial class NativeClockOwnerTests
{
 sealed class ControlledPhysicalEffects:IFinancialNativePhysicalEffects
 {public int Calls;public ValueTask<T> RunNativeRpcAsync<T>(Func<CancellationToken,Task<T>> operation,CancellationToken ct){Calls++;return new(operation(ct));}}
 [Fact]public async Task Genuine_native_clock_port_confirms_before_timer_without_acknowledging_input()
 {
  await using var f=new Fixture();using var sources=f.Create();var io=new ControlledPhysicalEffects();var hook=new FinancialNativeClockObserver(f.Clock,sources,f.Native,io);f.Clock.BindOriginalNativeClockObserver(hook);var callbacks=0;
  using var frame=f.Clock.EnterReplayFrame(f.Binding.RunId,f.Binding.WorkerGeneration,Guid.NewGuid());using var timer=f.Clock.Schedule("actual-monitor",TimeSpan.FromTicks(1),Timeout.InfiniteTimeSpan,_=>{Assert.Single(f.Native.Clocks);Assert.Equal(1100,f.Clock.GetTimestamp());callbacks++;return ValueTask.CompletedTask;});await f.Clock.AdvanceAndDrainAsync(1200,0,default);
  Assert.Equal(1,callbacks);Assert.Equal(2,io.Calls);Assert.Equal(1200,hook.LastConfirmedOriginalNs);Assert.Equal(0,f.Native.InputAcks);Assert.Equal(0,f.Reader.Reads);
 }
 [Fact]public async Task Pending_uncommitted_actual_input_cannot_clock_advance_or_ack_in_timer_hook()
 {
  await using var f=new Fixture();var sources=f.Create();var io=new ControlledPhysicalEffects();var hook=new FinancialNativeClockObserver(f.Clock,sources,f.Native,io);
  sources.NativeEpoch.Apply(new(){Source=1,Sequence=1,Ordinal=1407,Instrument=123,Publisher=1,ProviderSequence=17,EventNs=1000,ReceiveNs=1100,AvailableNs=1200,Price=6000000000000,TradeSize=1});await Assert.ThrowsAsync<InvalidOperationException>(()=>hook.SynchronizeClockBeforeInstantAsync(1200,default).AsTask());Assert.Equal(0,io.Calls);Assert.Empty(f.Native.Clocks);Assert.Equal(0,f.Native.InputAcks);
  // Test teardown only: this controlled native produced no trade publications/journal obligations.
  sources.NativeEpoch.Acknowledge(1);sources.Dispose();
 }
 [Fact]public async Task Actual_native_clock_failure_prevents_timer_and_keeps_input_ack_zero()
 {
  await using var f=new Fixture();using var sources=f.Create();f.Native.RejectClock=true;var io=new ControlledPhysicalEffects();f.Clock.BindOriginalNativeClockObserver(new FinancialNativeClockObserver(f.Clock,sources,f.Native,io));var called=false;
  using var frame=f.Clock.EnterReplayFrame(f.Binding.RunId,f.Binding.WorkerGeneration,Guid.NewGuid());using var timer=f.Clock.Schedule("monitor",TimeSpan.FromTicks(1),Timeout.InfiniteTimeSpan,_=>{called=true;return ValueTask.CompletedTask;});await Assert.ThrowsAsync<InvalidDataException>(()=>f.Clock.AdvanceAndDrainAsync(1200,0,default).AsTask());Assert.False(called);Assert.Equal(1000,f.Clock.GetTimestamp());Assert.Equal(0,f.Native.InputAcks);
 }
 [Fact]public async Task Foreign_native_instance_rejected_even_with_same_generation()
 {await using var f=new Fixture();using var sources=f.Create();using var foreign=new Native(f.Native.Generation);Assert.Throws<InvalidDataException>(()=>new FinancialNativeClockObserver(f.Clock,sources,foreign,new ControlledPhysicalEffects()));Assert.Equal(0,f.Reader.Reads);}
}
