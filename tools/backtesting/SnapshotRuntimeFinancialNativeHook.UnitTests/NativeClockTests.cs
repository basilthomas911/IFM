using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public class NativeClockTests
{
 static EsDailyNumber N()=>new(EsDailyNumericType.Int64,"ns","Controlled.v1","0");
 static SnapshotFinancialClock Clock()=>new(new("Identity.v1","1","Source.UTC","Scenario.UTC","Physical.Monotonic",N(),N(),new(EsDailyNumericType.Int64,"ratio","Controlled.v1","1"),new(EsDailyNumericType.Int64,"ratio","Controlled.v1","1")),Guid.NewGuid(),Guid.NewGuid(),new(4,20),_=>ValueTask.CompletedTask);
 sealed class Observer(SnapshotFinancialClock clock,Func<long,CancellationToken,ValueTask> call):ISnapshotFinancialNativeClockObserver
 {public SnapshotFinancialClock OriginalClock=>clock;public Guid RunId{get;init;}=clock.RunId!.Value;public Guid WorkerGeneration{get;init;}=clock.Generation!.Value;public ValueTask SynchronizeClockBeforeInstantAsync(long ns,CancellationToken ct)=>call(ns,ct);}
 [Fact]public async Task Actual_clock_confirmation_precedes_timer_and_final_clock_without_input_ack()
 {
  await using var c=Clock();var trace=new List<string>();var observer=new Observer(c,(n,_)=>{trace.Add($"native:{n}:managed:{c.GetTimestamp()}");return ValueTask.CompletedTask;});c.BindOriginalNativeClockObserver(observer);
  using var frame=c.EnterReplayFrame(c.RunId!.Value,c.Generation!.Value,Guid.NewGuid());using var timer=c.Schedule("actual-monitor",TimeSpan.FromTicks(1),Timeout.InfiniteTimeSpan,_=>{trace.Add($"timer:{c.GetTimestamp()}");return ValueTask.CompletedTask;});
  await c.AdvanceAndDrainAsync(200,0,default);Assert.Equal(new[]{"native:100:managed:0","timer:100","native:200:managed:100"},trace);Assert.Equal(200,c.GetTimestamp());
 }
 [Theory][InlineData(0)][InlineData(1)][InlineData(2)]public async Task Foreign_clock_run_or_generation_cannot_bind(int mismatch)
 {
  await using var c=Clock();await using var other=Clock();var observer=new Observer(mismatch==0?other:c,(_,_)=>ValueTask.CompletedTask){RunId=mismatch==1?Guid.NewGuid():c.RunId!.Value,WorkerGeneration=mismatch==2?Guid.NewGuid():c.Generation!.Value};Assert.Throws<InvalidOperationException>(()=>c.BindOriginalNativeClockObserver(observer));
 }
 [Fact]public async Task Binding_is_one_shot_and_must_precede_timer_registration()
 {
  await using var c=Clock();var o=new Observer(c,(_,_)=>ValueTask.CompletedTask);c.BindOriginalNativeClockObserver(o);Assert.Throws<InvalidOperationException>(()=>c.BindOriginalNativeClockObserver(o));await using var other=Clock();using var timer=other.Schedule("owner",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>ValueTask.CompletedTask);Assert.Throws<InvalidOperationException>(()=>other.BindOriginalNativeClockObserver(new Observer(other,(_,_)=>ValueTask.CompletedTask)));
 }
 [Theory][InlineData(false)][InlineData(true)]public async Task Failed_or_cancelled_native_clock_prevents_timer_and_managed_advance(bool cancel)
 {
  await using var c=Clock();using var cts=new CancellationTokenSource();var callbacks=0;var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  c.BindOriginalNativeClockObserver(new Observer(c,async(_,ct)=>{entered.SetResult();if(cancel)await Task.Delay(Timeout.Infinite,ct);else throw new InvalidDataException("actual-native-clock-rejected");}));
  using var frame=c.EnterReplayFrame(c.RunId!.Value,c.Generation!.Value,Guid.NewGuid());using var timer=c.Schedule("monitor",TimeSpan.FromTicks(1),Timeout.InfiniteTimeSpan,_=>{callbacks++;return ValueTask.CompletedTask;});var advance=c.AdvanceAndDrainAsync(200,0,cts.Token).AsTask();await entered.Task;if(cancel){cts.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>advance);}else await Assert.ThrowsAsync<InvalidDataException>(()=>advance);
  Assert.Equal(0,callbacks);Assert.Equal(0,c.GetTimestamp());Assert.Throws<InvalidOperationException>(()=>c.AcquireProtectionLease(c.RunId!.Value,c.Generation!.Value));await Assert.ThrowsAsync<InvalidOperationException>(()=>c.AdvanceAndDrainAsync(200,1,default).AsTask());
 }
}
