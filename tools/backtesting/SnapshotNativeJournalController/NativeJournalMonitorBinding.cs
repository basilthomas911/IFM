using TomasAI.IFM.Application.Backtesting.CaseSupervision;
/// <summary>Owns the actual external-resource-monitor wait. Fault closes the SAME original
/// source admission immediately; disposal joins only this binding, not its parent source task.</summary>
public sealed class NativeJournalMonitorBinding:IAsyncDisposable
{
 readonly CancellationTokenSource stop=new();readonly Task watching;string? failure;int disposed;
 public string? Failure=>Volatile.Read(ref failure);
 public NativeJournalMonitorBinding(AttemptSupervisor owner,Task actualMonitor)
 {
  ArgumentNullException.ThrowIfNull(actualMonitor);var armed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  async Task Watch(){try{await armed.Task.WaitAsync(stop.Token);await actualMonitor.WaitAsync(stop.Token);}catch(OperationCanceledException)when(stop.IsCancellationRequested){}catch(Exception error){var text=error.ToString();Volatile.Write(ref failure,text[..Math.Min(text.Length,2048)]);owner.FailResource("NATIVE.JOURNAL.EXTERNAL_MONITOR_FAILED");}}
  watching=Watch();try{owner.TrackExpectedWait(watching);armed.SetResult();}catch{stop.Cancel();throw;}
 }
 public async ValueTask DisposeAsync(){if(Interlocked.Exchange(ref disposed,1)!=0)return;stop.Cancel();try{await watching.ConfigureAwait(false);}finally{stop.Dispose();}}
}
