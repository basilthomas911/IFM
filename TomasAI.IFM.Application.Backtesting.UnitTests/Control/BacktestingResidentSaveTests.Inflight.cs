using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSaveTests
{
 sealed class GatedStore:IBacktestingResidentResultStore
 {
  public int Calls;public readonly TaskCompletionSource<bool> Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);public readonly TaskCompletionSource<BacktestingResidentSavedArtifact> Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
  public Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot s,CancellationToken t){Calls++;Entered.TrySetResult(true);return Release.Task.WaitAsync(t);}
 }
 [Fact]public async Task Inflight_save_is_single_and_blocks_replacement_until_writer_joins()
 {
  var store=new GatedStore();await using var scope=new Scope(store);var s=scope.Session;var runner=new Runner((_,_)=>Task.FromResult(Result()));var executed=await Execute(s,runner,"Completed");var run=executed.Run;var request=new BacktestingResidentSaveInput(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid());var saving=s.SaveAsync(request);Task<BacktestingResidentOutput>? duplicate=null;
  try{await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal("Saving",s.Output(run.RunId).SaveState);Assert.Equal("Completed",s.Output(run.RunId).ExecutionOutcome);Assert.Null(s.Status().ActiveRun);Assert.Throws<BacktestingControlFailure>(()=>s.Start(Input()));Assert.Throws<BacktestingControlFailure>(()=>s.AcquireConfigurationChange());await Assert.ThrowsAsync<BacktestingControlFailure>(()=>s.DiscardAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid())));duplicate=s.SaveAsync(request);Assert.False(duplicate.IsCompleted);Assert.Equal(1,store.Calls);}
  finally{store.Release.TrySetResult(new(new('d',64),100,new('d',64)));}
  var saved=await saving;if(duplicate is not null)await duplicate;Assert.Equal("Saved",saved.SaveState);Assert.Equal(1,runner.Calls);Assert.Equal(1,store.Calls);Assert.Equal(saved.StatusRows.Length,saved.StatusRows.Select(x=>x.Id).Distinct().Count());Assert.NotNull(saved.Measurements!.ReplayMilliseconds);Assert.NotNull(saved.Measurements.JoinedRunMilliseconds);
 }
}
