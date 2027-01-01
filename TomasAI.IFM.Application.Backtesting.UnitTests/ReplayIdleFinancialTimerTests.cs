using TomasAI.IFM.Application.Backtesting.Replay;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
public sealed class ReplayIdleFinancialTimerTests(Xunit.Abstractions.ITestOutputHelper output)
{
 static readonly DateTimeOffset Start=new(2026,11,4,14,30,0,TimeSpan.Zero);
 static (ReplayTimeProvider Clock,ReplayCausalBarrier Barrier,ReplayCausalWorkRegistry Work,ReplayBusinessScheduler Scheduler) Create()
 {
  var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
  return(clock,barrier,work,new(clock,barrier,work));
 }
 [Fact]public async Task Sparse_three_hour_32_minute_gap_coalesces_only_idle_ticks_and_refreshes_before_the_original_source_cut()
 {
  var (clock,barrier,work,scheduler)=Create();using(scheduler)
  {
   var freshThrough=Start.AddSeconds(2);var cachedAt=Start;var counts=new Dictionary<string,int>();
   void Called(string name){counts[name]=counts.GetValueOrDefault(name)+1;}
   scheduler.Schedule("EsDailyExecution.Monitor",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),_=>{Called("monitor");return ValueTask.CompletedTask;});
   scheduler.Schedule("EsDailyExecution.Refill",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),_=>{Called("refill");return ValueTask.CompletedTask;});
   scheduler.Schedule("EsDailyExecution.Exposure",TimeSpan.FromMilliseconds(2000d/3),TimeSpan.FromMilliseconds(2000d/3),_=>{Called("exposure");freshThrough=clock.GetUtcNow().AddSeconds(2);return ValueTask.CompletedTask;});
   scheduler.Schedule("EsDailySnapshot.FinancialCache",TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(1),_=>{Called("cache");if(clock.GetUtcNow()<=freshThrough)cachedAt=clock.GetUtcNow();return ValueTask.CompletedTask;});
   var root=barrier.BeginFrame(clock.Identity,1);var rows=new List<DateTimeOffset>{Start};var target=Start.AddHours(3).AddMinutes(32).AddSeconds(30);long skipped=0;var dispatches=0;
   using(work.EnterRoot(root))
   {
    await scheduler.DispatchDueAsync(root,default);
    while(clock.NextTimerUtc is{} due&&due<target)
    {
     skipped+=scheduler.CoalesceIdleFinancialTimersBefore(target);due=clock.NextTimerUtc!.Value;
     clock.AdvanceClockTo(due);await scheduler.DispatchDueAsync(root,default);Assert.InRange(++dispatches,1,32);
    }
    clock.AdvanceClockTo(target);rows.Add(target);
    Assert.True(cachedAt>=target.AddSeconds(-1));Assert.True(freshThrough>=target);
    await scheduler.DispatchDueAsync(root,default);
   }
   Assert.Equal(new[]{Start,target},rows);Assert.True(skipped>60000);Assert.All(counts.Values,n=>Assert.InRange(n,1,16));
   output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{GapSeconds=(target-Start).TotalSeconds,OriginalSourceRows=rows.Count,CoalescedPeriodicCallbacks=skipped,DispatchedTimerInstants=dispatches,Callbacks=counts,AuthorityCacheFreshAtSourceCut=cachedAt>=target.AddSeconds(-1),ExposureFreshAtSourceCut=freshThrough>=target}));
   root.CompleteAfterDurableEffectsRegistered();
  }
 }
 [Fact]public async Task One_shot_material_timer_is_never_shifted_and_can_change_admission_before_any_later_jump()
 {
  var(clock,barrier,work,scheduler)=Create();using(scheduler)
  {
   var materialDue=Start.AddMinutes(10);var materialAt=(DateTimeOffset?)null;var flat=true;
   scheduler.Schedule("EsDailyExecution.Monitor",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),_=>ValueTask.CompletedTask);
   scheduler.Schedule("EsDailyExecution.Exposure",TimeSpan.FromMinutes(10),Timeout.InfiniteTimeSpan,_=>{materialAt=clock.GetUtcNow();flat=false;return ValueTask.CompletedTask;});
   var root=barrier.BeginFrame(clock.Identity,1);using(work.EnterRoot(root))
   {
    await scheduler.DispatchDueAsync(root,default);
    while(flat)
    {
     scheduler.CoalesceIdleFinancialTimersBefore(Start.AddHours(3));var due=clock.NextTimerUtc!.Value;Assert.True(due<=materialDue);
     clock.AdvanceClockTo(due);await scheduler.DispatchDueAsync(root,default);
    }
   }
   Assert.Equal(materialDue,materialAt);Assert.Equal(materialDue,clock.GetUtcNow());root.CompleteAfterDurableEffectsRegistered();
  }
 }
 [Fact]public async Task Explicit_session_flatten_boundary_is_observed_before_a_later_source_cut()
 {
  var(clock,barrier,work,scheduler)=Create();using(scheduler)
  {
   var flatten=Start.AddHours(1);DateTimeOffset? observed=null;
   scheduler.Schedule("EsDailyExecution.Monitor",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),_=>{if(clock.GetUtcNow()>=flatten)observed=clock.GetUtcNow();return ValueTask.CompletedTask;});
   var root=barrier.BeginFrame(clock.Identity,1);using(work.EnterRoot(root))
   {
    await scheduler.DispatchDueAsync(root,default);
    while(observed is null)
    {
     scheduler.CoalesceIdleFinancialTimersBefore(flatten);var next=clock.NextTimerUtc!.Value;Assert.True(next<=flatten);
     clock.AdvanceClockTo(next);await scheduler.DispatchDueAsync(root,default);
    }
   }
   Assert.Equal(flatten,observed);Assert.Equal(flatten,clock.GetUtcNow());root.CompleteAfterDurableEffectsRegistered();
  }
 }
 [Fact]public async Task Unreviewed_periodic_timer_and_due_work_keep_their_original_callbacks()
 {
  var(clock,barrier,work,scheduler)=Create();using(scheduler)
  {
   var due=new List<DateTimeOffset>();scheduler.Schedule("material-periodic",TimeSpan.FromMinutes(1),TimeSpan.FromMinutes(1),_=>{due.Add(clock.GetUtcNow());return ValueTask.CompletedTask;});
   scheduler.Schedule("EsDailyExecution.Monitor",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),_=>ValueTask.CompletedTask);
   var root=barrier.BeginFrame(clock.Identity,1);using(work.EnterRoot(root))
   {
    clock.DispatchDueTimers();Assert.Equal(0,scheduler.CoalesceIdleFinancialTimersBefore(Start.AddHours(1)));await scheduler.DispatchDueAsync(root,default);
    var target=Start.AddMinutes(3);
    while(clock.NextTimerUtc<=target)
    {
     scheduler.CoalesceIdleFinancialTimersBefore(target);clock.AdvanceClockTo(clock.NextTimerUtc!.Value);await scheduler.DispatchDueAsync(root,default);
    }
   }
   Assert.Equal(new[]{Start.AddMinutes(1),Start.AddMinutes(2),Start.AddMinutes(3)},due);root.CompleteAfterDurableEffectsRegistered();
  }
 }
}
