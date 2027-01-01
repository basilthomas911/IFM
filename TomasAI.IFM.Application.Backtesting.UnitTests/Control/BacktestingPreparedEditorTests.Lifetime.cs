using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed partial class BacktestingPreparedEditorTests
{
 [Fact] public async Task Active_run_blocks_editor_and_impact_before_any_store_read()
 {
  var (config,payload)=Fixture();var store=new Store();await using var resident=new BacktestingResidentSession(TimeProvider.System);
  var release=new TaskCompletionSource<BacktestingResidentRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  resident.Bind(new(Guid.NewGuid(),1,new("Unit",new('a',64),new('b',64),payload.SessionDate,payload.SessionDate),["MorningBull"],1),new HoldingRunner(entered,release));
  var coordinator=new BacktestingPreparedConfigurationCoordinator(store,resident,[]);resident.Start(new(Guid.NewGuid(),payload.SessionDate,payload.SessionDate,100000,new('a',64),new('b',64)));
  try
  {
   await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));var error=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>coordinator.EditorAsync(default));Assert.Equal(409,error.Status);
   var impact=await coordinator.ImpactAsync(new(Guid.NewGuid(),0,config.Definition,payload.SessionDate,["MorningBull"]),default);Assert.False(impact.CanApply);Assert.Equal("BACKTEST.RESIDENT.RUN_ACTIVE",impact.Reason);Assert.Equal(0,store.Reads);Assert.Equal(0,store.Writes);
  }
  finally{release.TrySetResult(new(BacktestingResidentOutcome.NoTrade,"Unit",JsonSerializer.SerializeToElement(new{})));using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));await resident.StopAndJoinAsync(deadline.Token);}
 }
 sealed class HoldingRunner(TaskCompletionSource entered,TaskCompletionSource<BacktestingResidentRunResult> release):IBacktestingResidentRunner
 {public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext context,CancellationToken token){entered.TrySetResult();return release.Task;}}
}

