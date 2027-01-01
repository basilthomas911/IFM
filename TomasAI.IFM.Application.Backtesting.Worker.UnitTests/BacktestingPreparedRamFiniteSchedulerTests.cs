using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingPreparedRamFiniteSchedulerTests
{
 static (ReplayTimeProvider Clock,ReplayCausalBarrier Barrier,ReplayCausalWorkRegistry Work,ReplayBusinessScheduler Scheduler) Setup()
 {
  var clock=new ReplayTimeProvider(new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
  var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
  return(clock,barrier,work,new(clock,barrier,work));
 }
 [Fact]
 public async Task CurrentFiniteMaterialWorkCompletesBeforeTheCoordinatorCanAdvanceVirtualTime()
 {
  var f=Setup();using var scheduler=f.Scheduler;var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var calls=0;using var owner=scheduler.Schedule("finite-admission",TimeSpan.Zero,Timeout.InfiniteTimeSpan,
   async token=>{calls++;await release.Task.WaitAsync(token);});
  var root=f.Barrier.BeginFrame(f.Clock.Identity,1);var time=f.Clock.GetUtcNow();
  using(f.Work.EnterRoot(root)){
   var pending=scheduler.DispatchFiniteDueAsync(root,new HashSet<string>{"finite-admission"},default).AsTask();
   Assert.False(pending.IsCompleted);Assert.Equal(1,calls);Assert.Equal(time,f.Clock.GetUtcNow());
   release.SetResult();await pending;Assert.False(scheduler.HasDueWork);
  }
  root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,f.Barrier.OutstandingCount);
 }
 [Fact]
 public async Task DelayedMaterialWorkerReentersAnActualLiveRootAfterTheTemporarySourceScopeExpires()
 {
  var f=Setup();using var scheduler=f.Scheduler;var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
  var replay=new EsDailyReplayExecutionBinding(f.Clock,scheduler,"IsolatedPaper",1,1);
  replay.BindRamSource(new(new(EsDailyRamSourceKind.PreparedHistorical,f.Clock.Identity.RunId,Guid.NewGuid(),
   new(f.Clock.Identity.RunId,new(2026,11,4),"ES20261218","PreparedHistorical.v1")),8));
  replay.BindMaterialScope(()=>f.Work.EnterRoot(root));
  var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Task delayed;
  using(f.Work.EnterRoot(root))delayed=Task.Run(async()=>{
   await release.Task;
   Assert.Throws<InvalidOperationException>(()=>{_=f.Clock.ReplayFrameId;});
   using(replay.EnterMaterialScope())Assert.Equal(root.FrameId,f.Clock.ReplayFrameId);
  });
  release.SetResult();await delayed;
  root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,f.Barrier.OutstandingCount);
 }
 [Fact]
 public async Task FutureFillOrUnknownCallbackCannotEnterTheFiniteAdmissionDrain()
 {
  var f=Setup();using var scheduler=f.Scheduler;var called=false;
  using var owner=scheduler.Schedule("future-fill-wait",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>{called=true;return ValueTask.CompletedTask;});
  var root=f.Barrier.BeginFrame(f.Clock.Identity,1);var time=f.Clock.GetUtcNow();
  using(f.Work.EnterRoot(root)){
   var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>scheduler.DispatchFiniteDueAsync(root,new HashSet<string>{"finite-admission"},default).AsTask());
   Assert.Contains("NOT_FINITE_ADMITTED",error.Message);Assert.False(called);Assert.True(scheduler.HasDueWork);Assert.Equal(time,f.Clock.GetUtcNow());
  }
  root.CompleteAfterDurableEffectsRegistered();
 }
 [Fact]
 public async Task AReplacementJobIsCheckedBeforeItExecutesInTheSameRoot()
 {
  var f=Setup();using var scheduler=f.Scheduler;var called=false;
  using var owner=scheduler.Schedule("finite-admission",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>{
   scheduler.Schedule("undeclared-replacement",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>{called=true;return ValueTask.CompletedTask;});
   return ValueTask.CompletedTask;
  });
  var root=f.Barrier.BeginFrame(f.Clock.Identity,1);
  using(f.Work.EnterRoot(root))await Assert.ThrowsAsync<InvalidOperationException>(()=>scheduler.DispatchFiniteDueAsync(root,new HashSet<string>{"finite-admission"},default).AsTask());
  Assert.False(called);Assert.True(scheduler.HasDueWork);root.CompleteAfterDurableEffectsRegistered();
 }
}
