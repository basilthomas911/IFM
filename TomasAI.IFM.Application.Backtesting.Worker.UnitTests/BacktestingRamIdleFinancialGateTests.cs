using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingRamIdleFinancialGateTests
{
 static EsDailyWaveFinancialInput Flat()=>new(){AdmissionRevision=1,AdmissionState=EsDailyStrategyAdmissionState.Normal,PositionState=EsDailyWavePositionState.Flat,SignedQuantity=0};
 static bool Eligible(EsDailyWaveFinancialInput input,int openings=0,int receipts=0,long work=1,bool ready=true,bool due=false)
  =>BacktestingPreparedRamFinancialSourceOwner.CanCoalesceIdle(input,openings,receipts,work,ready,due);
 [Fact]public void Only_proven_normal_flat_without_pending_material_or_causal_work_can_coalesce()
 {
  var flat=Flat();Assert.True(Eligible(flat));Assert.False(Eligible(flat,openings:1));Assert.False(Eligible(flat,receipts:1));Assert.False(Eligible(flat,work:2));Assert.False(Eligible(flat,ready:false));Assert.False(Eligible(flat,due:true));
  foreach(var state in new[]{EsDailyWavePositionState.OpeningPending,EsDailyWavePositionState.Open,EsDailyWavePositionState.ClosingAdjustmentPending,EsDailyWavePositionState.UnavailableUnresolved})Assert.False(Eligible(flat with{PositionState=state}));
  Assert.False(Eligible(flat with{AdmissionState=EsDailyStrategyAdmissionState.RecoveryPending}));Assert.False(Eligible(flat with{AdmissionRevision=0}));Assert.False(Eligible(flat with{SignedQuantity=1}));
  Assert.False(Eligible(flat with{HandoffGroupId=Guid.NewGuid()}));Assert.False(Eligible(flat with{OpeningOperationId=Guid.NewGuid()}));Assert.False(Eligible(flat with{ClosingOperationId=Guid.NewGuid()}));Assert.False(Eligible(flat with{AdjustmentOperationId=Guid.NewGuid()}));Assert.False(Eligible(flat with{Reason="Unconfirmed"}));
 }
 [Theory]
 [InlineData(EsDailyWavePositionState.OpeningPending)]
 [InlineData(EsDailyWavePositionState.Open)]
 [InlineData(EsDailyWavePositionState.ClosingAdjustmentPending)]
 public async Task Pending_open_and_closing_states_execute_every_periodic_and_material_callback(EsDailyWavePositionState state)
 {
  var start=new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero);var clock=new ReplayTimeProvider(start,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
  using var scheduler=new ReplayBusinessScheduler(clock,barrier,work);var callbacks=0;DateTimeOffset? materialAt=null;
  scheduler.Schedule("EsDailyExecution.Monitor",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),_=>{callbacks++;return ValueTask.CompletedTask;});
  scheduler.Schedule("durable-close-deadline",TimeSpan.FromSeconds(1),Timeout.InfiniteTimeSpan,_=>{materialAt=clock.GetUtcNow();return ValueTask.CompletedTask;});
  var input=Flat() with{PositionState=state};var root=barrier.BeginFrame(clock.Identity,1);var target=start.AddSeconds(2);
  using(work.EnterRoot(root))
  {
   await scheduler.DispatchDueAsync(root,default);
   while(clock.NextTimerUtc<=target)
   {
    if(Eligible(input))scheduler.CoalesceIdleFinancialTimersBefore(target);
    clock.AdvanceClockTo(clock.NextTimerUtc!.Value);await scheduler.DispatchDueAsync(root,default);
   }
  }
  Assert.Equal(9,callbacks);Assert.Equal(start.AddSeconds(1),materialAt);root.CompleteAfterDurableEffectsRegistered();
 }
}
