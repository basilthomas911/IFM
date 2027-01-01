using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentRunViewTests
{
 [Fact]public async Task Cancellation_keeps_partial_and_waits_for_callbacks()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var entered=Signal<bool>();var started=Signal<bool>();var release=Signal<bool>();var returning=Signal<bool>();CancellationTokenRegistration registration=default;
  s.Bind(Binding(),new Runner(async(c,t)=>{c.Results!.Publish(Batch(1,c));registration=t.Register(()=>{started.TrySetResult(true);release.Task.GetAwaiter().GetResult();});entered.TrySetResult(true);try{await Task.Delay(Timeout.Infinite,t);return Summary();}finally{returning.TrySetResult(true);}}));
  var run=s.Start(Input());Task<BacktestingRunReceipt>? stop=null;
  try{await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));stop=s.StopAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid()));await started.Task.WaitAsync(TimeSpan.FromSeconds(5));await returning.Task.WaitAsync(TimeSpan.FromSeconds(5));await Task.Delay(10);Assert.False(stop.IsCompleted);Assert.False(s.Run(run.RunId).IsTerminal);Assert.Single(s.Output(run.RunId).View!.Batches);Assert.False(s.Status().CanStart);}
  finally{release.TrySetResult(true);}
  if(stop is not null)await stop.WaitAsync(TimeSpan.FromSeconds(5));registration.Dispose();await s.Completion;var output=s.Output(run.RunId);Assert.Equal("Cancelled",output.ExecutionOutcome);Assert.True(output.View!.IsPartial);Assert.Single(output.View.Batches);Assert.True(output.Run.IsTerminal);
 }
}
