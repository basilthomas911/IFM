using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSaveTests
{
 [Fact]public async Task Discard_releases_failed_output_without_replay_and_preserves_outcome_date_epoch()
 {
  var store=new Store();await using var scope=new Scope(store);var s=scope.Session;var runner=new Runner((_,_)=>Task.FromResult(Result()));var executed=await Execute(s,runner,"Completed");var run=executed.Run;
  var original=s.Output(run.RunId);await s.SaveAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid()));var discarded=await s.DiscardAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid()));Assert.Equal("Discarded",discarded.SaveState);Assert.Equal("Completed",discarded.ExecutionOutcome);Assert.Equal(original.SourceEpoch,discarded.SourceEpoch);Assert.Equal(original.SessionDate,discarded.SessionDate);Assert.Null(discarded.View);Assert.Null(discarded.Result);Assert.True(s.Status().CanStart);Assert.Equal(1,runner.Calls);Assert.Equal(1,store.Calls);
 }
}
