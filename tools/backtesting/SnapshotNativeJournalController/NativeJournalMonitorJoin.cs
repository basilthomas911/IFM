public static class NativeJournalMonitorJoin
{
 public static async Task JoinAsync(Task actualMonitor,CancellationTokenSource originalStop,Exception? primary)
 {
  try{await actualMonitor.ConfigureAwait(false);}
  catch(OperationCanceledException)when(originalStop.IsCancellationRequested){}
  catch(Exception secondary)when(primary is not null){var text=secondary.ToString();primary.Data["NATIVE.JOURNAL.MONITOR_JOIN_FAILURE"]=text[..Math.Min(text.Length,2048)];}
 }
}
