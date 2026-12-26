using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public class FinancialClockTests
{
 static EsDailyNumber N(string value,string unit)=>new(EsDailyNumericType.Int64,unit,"ControlledComponent.v1",value);
 static EsDailyClockMapping Map()=>new("Identity.v1","1","Source.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio"));
 static readonly Guid Run=Guid.NewGuid(),Generation=Guid.NewGuid();
 [Fact]public async Task Timers_run_in_logical_order_and_every_effect_joins_before_later_time()
 {
  var trace=new List<string>();await using var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(4,20),_=>{trace.Add("join");return ValueTask.CompletedTask;});
  using var scope=clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());using var timer=clock.Schedule("actual-owner",TimeSpan.FromTicks(1),TimeSpan.FromTicks(1),_=>{trace.Add(clock.GetTimestamp().ToString());return ValueTask.CompletedTask;});
  await clock.AdvanceAndDrainAsync(300,0,default);Assert.Equal(new[]{"100","join","200","join","300","join","join"},trace);Assert.Equal(300,clock.GetTimestamp());
 }
 [Fact]public async Task Busy_advance_has_no_wait_queue_and_effect_failure_poison_is_sticky()
 {
  var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  await using var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(2,2),async token=>{entered.TrySetResult();await release.Task.WaitAsync(token);});using var scope=clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());
  var advance=clock.AdvanceAndDrainAsync(100,0,default).AsTask();await entered.Task;await Assert.ThrowsAsync<InvalidOperationException>(()=>clock.AdvanceAndDrainAsync(200,0,default).AsTask());release.SetResult();await advance;
  await Assert.ThrowsAsync<InvalidDataException>(()=>clock.AdvanceAndDrainAsync(100,0,default).AsTask());await Assert.ThrowsAsync<InvalidOperationException>(()=>clock.AdvanceAndDrainAsync(200,0,default).AsTask());
 }
 [Fact]public async Task Missing_frame_and_rebased_financial_mapping_fail_closed()
 {
  Assert.Throws<NotSupportedException>(()=>new SnapshotFinancialClock(Map() with{ScenarioOriginNs=N("100","ns")},Run,Generation,new(2,2),_=>ValueTask.CompletedTask));
  await using var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(2,2),_=>ValueTask.CompletedTask);await Assert.ThrowsAsync<InvalidOperationException>(()=>clock.AdvanceAndDrainAsync(100,0,default).AsTask());
 }
 [Fact]public async Task Registration_and_callback_budgets_remain_finite()
 {
  await using var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(1,2),_=>ValueTask.CompletedTask);using var scope=clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());using var timer=clock.CreateTimer(_=>{},null,TimeSpan.Zero,TimeSpan.FromTicks(1));Assert.Throws<InvalidOperationException>(()=>clock.CreateTimer(_=>{},null,TimeSpan.Zero,Timeout.InfiniteTimeSpan));await Assert.ThrowsAsync<InvalidOperationException>(()=>clock.AdvanceAndDrainAsync(300,0,default).AsTask());
 }
 [Fact]public async Task Disposal_cancels_owned_barrier_and_joins_actual_advance()
 {
  var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var joined=false;var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(1,2),async token=>{entered.TrySetResult();try{await Task.Delay(Timeout.Infinite,token);}finally{joined=true;}});using var scope=clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());var advance=clock.AdvanceAndDrainAsync(100,0,default).AsTask();await entered.Task;await clock.DisposeAsync();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>advance);Assert.True(joined);
 }
 [Fact]public async Task Readiness_requires_real_effect_join_and_registered_timer_and_expires_even_at_equal_time()
 {
  await using var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(4,20),_=>ValueTask.CompletedTask,1793802780000001000);using var scope=clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());using var timer=clock.Schedule("ControlledTimerNotAHostReadinessClaim",Timeout.InfiniteTimeSpan,Timeout.InfiniteTimeSpan,_=>ValueTask.CompletedTask);
  Assert.Throws<InvalidOperationException>(()=>clock.AcquireProtectionLease(Run,Generation));await clock.AdvanceAndDrainAsync(1793802780000001000,0,default);using var lease=clock.AcquireProtectionLease(Run,Generation);lease.RequireCurrent();await clock.AdvanceAndDrainAsync(1793802780000001000,1,default);Assert.Throws<InvalidOperationException>(()=>lease.RequireCurrent());timer.Dispose();Assert.Throws<InvalidOperationException>(()=>clock.AcquireProtectionLease(Run,Generation));
 }
 [Fact]public async Task Initial_capture_seed_does_not_replay_decades_of_periodic_timers()
 {
  var callbacks=0;const long start=1793802780000001000;await using var clock=new SnapshotFinancialClock(Map(),Run,Generation,new(4,4),_=>ValueTask.CompletedTask,start);using var scope=clock.EnterReplayFrame(Run,Generation,Guid.NewGuid());using var timer=clock.Schedule("Controlled",TimeSpan.FromMilliseconds(250),TimeSpan.FromMilliseconds(250),_=>{callbacks++;return ValueTask.CompletedTask;});await clock.AdvanceAndDrainAsync(start+500000000,0,default);Assert.Equal(2,callbacks);Assert.Equal(start+500000000,clock.GetTimestamp());
 }
}
