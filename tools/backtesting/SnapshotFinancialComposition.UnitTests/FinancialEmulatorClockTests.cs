using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FinancialEmulatorClockTests
{
 static SnapshotFinancialClock Clock(Guid run,Guid generation,Func<CancellationToken,ValueTask> join)
 {
  EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"Controlled",s);
  return new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),run,generation,new(16,64),join,1000);
 }
 [Fact]public async Task Broker_callback_runs_at_real_logical_due_time_then_waits_for_the_actual_effect_join()
 {
  var run=Guid.NewGuid();var gen=Guid.NewGuid();var callbacks=0;var joins=0;
  await using var clock=Clock(run,gen,_=>{joins++;return ValueTask.CompletedTask;});var adapter=new SnapshotFinancialEmulatorClock(clock,run,27,gen);
  Assert.Equal(27,adapter.RunGeneration);Assert.Same(clock,adapter.BusinessClock);
  using var frame=clock.EnterReplayFrame(run,gen,Guid.NewGuid());var due=DateTime.UnixEpoch.AddTicks(20);
  adapter.ScheduleBrokerResponse(Guid.NewGuid(),due,()=>{Assert.Equal(due,adapter.UtcNow);Assert.NotNull(clock.ReplayFrameId);callbacks++;});
  await clock.AdvanceAndDrainAsync(1900,0,default);Assert.Equal(0,callbacks);await clock.AdvanceAndDrainAsync(2000,1,default);Assert.Equal(1,callbacks);Assert.Equal(3,joins);
  await clock.AdvanceAndDrainAsync(3000,2,default);Assert.Equal(1,callbacks);
 }
 [Fact]public async Task Explicit_recipe_preserves_all_economic_inputs_and_uses_the_actual_control_generation_scope()
 {
  var run=Guid.NewGuid();var gen=Guid.NewGuid();await using var clock=Clock(run,gen,_=>ValueTask.CompletedTask);var adapter=new SnapshotFinancialEmulatorClock(clock,run,27,gen);
  var recipe=new FinancialEmulatorRecipe(1,"SnapshotFinancialEmulator.v1",run,27,"OwnedCase","USD",100000m,.65m,TimeSpan.TicksPerSecond,1,"IntradayEsVariationMargin.v1",25000m,2,TimeSpan.TicksPerMillisecond*7);
  var value=adapter.CreateScenario(recipe);Assert.Equal(recipe.StartingCash,value.StartingCash);Assert.Equal(recipe.PerLegCommission,value.PerLegCommission);Assert.Equal(recipe.IntradayFuturesMarginPerContractUsd,value.IntradayFuturesMarginPerContractUsd);Assert.Equal(2,value.ReplaySlippageTicks);Assert.Equal(TimeSpan.FromMilliseconds(7),value.ReplayBrokerResponseLatency);Assert.True(value.RequirePublishedMarketQuotes);Assert.Null(value.Faults);Assert.Equal("backtesting/"+run.ToString("N")+"/27",value.IsolationScope);
  Assert.Throws<InvalidDataException>(()=>adapter.CreateScenario(recipe with{ControlGeneration=28}));Assert.Throws<InvalidDataException>(()=>adapter.CreateScenario(recipe with{IntradayFuturesMarginPerContractUsd=null}));
 }
 [Fact]public async Task Missing_original_frame_foreign_clock_and_nonfuture_due_times_are_rejected()
 {
  var run=Guid.NewGuid();var gen=Guid.NewGuid();await using var clock=Clock(run,gen,_=>ValueTask.CompletedTask);
  Assert.Throws<InvalidDataException>(()=>new SnapshotFinancialEmulatorClock(clock,run,27,Guid.NewGuid()));var adapter=new SnapshotFinancialEmulatorClock(clock,run,27,gen);
  Assert.Throws<InvalidDataException>(()=>adapter.ScheduleBrokerResponse(Guid.NewGuid(),DateTime.UnixEpoch.AddTicks(20),()=>throw new Exception("Must not run")));
  using var frame=clock.EnterReplayFrame(run,gen,Guid.NewGuid());Assert.Throws<InvalidDataException>(()=>adapter.ScheduleOrderExpiry(Guid.NewGuid(),adapter.UtcNow,()=>throw new Exception("Must not run")));
 }
}
