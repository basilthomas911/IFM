using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSaveTests
{
 [Theory][InlineData("Completed")][InlineData("Cancelled")][InlineData("Failed")]
 public async Task Failed_save_retry_preserves_outcome_identity_and_never_replays(string outcome)
 {
  var store=new Store();await using var scope=new Scope(store);var s=scope.Session;var runner=new Runner(async(c,t)=>{if(outcome=="Failed")throw new InvalidOperationException("controlled");if(outcome=="Cancelled"){try{await Task.Delay(Timeout.Infinite,t);}catch(OperationCanceledException){}}return Result() with{IsPartial=outcome=="Cancelled"};});s.Bind(Binding(),runner);var input=Input();var run=s.Start(input);
  if(outcome=="Cancelled"){while(Volatile.Read(ref runner.Calls)==0)await Task.Delay(1);await s.StopAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid()));}await s.Completion;
  Assert.Equal(outcome,s.Output(run.RunId).ExecutionOutcome);Assert.False(s.Status().CanStart);var failed=await s.SaveAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid()));Assert.Equal("SaveFailed",failed.SaveState);Assert.Equal(outcome,failed.ExecutionOutcome);Assert.NotNull(failed.SaveError);Assert.Throws<BacktestingControlFailure>(()=>s.Start(Input()));
  var request=new BacktestingResidentSaveInput(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid());var saved=await s.SaveAsync(request,true);Assert.Equal("Saved",saved.SaveState);Assert.Equal(outcome,saved.ExecutionOutcome);Assert.Equal(1,runner.Calls);Assert.Equal(2,store.Calls);Assert.Same(store.Captured[0],store.Captured[1]);Assert.Equal(store.Encoded[0],store.Encoded[1]);Assert.Equal(input,store.Captured[0].Input);Assert.Null(store.Captured[0].Measurements.SaveMilliseconds);Assert.NotNull(saved.Measurements!.SaveMilliseconds);Assert.True(s.Status().CanStart);await s.SaveAsync(request,true);Assert.Equal(2,store.Calls);await s.StopAndJoinAsync();
 }
}
