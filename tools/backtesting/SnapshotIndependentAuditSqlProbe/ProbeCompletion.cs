public static class ProbeCompletion
{
 public static async Task WaitAsync(Task signal,Task actualOwner,CancellationToken token)
 {
  var completed=await Task.WhenAny(signal,actualOwner).WaitAsync(token).ConfigureAwait(false);
  if(completed==actualOwner){await actualOwner.ConfigureAwait(false);if(!signal.IsCompleted)throw new InvalidOperationException("AUDIT.PROBE.OWNER_COMPLETED_WITHOUT_SIGNAL");}
  await signal.WaitAsync(token).ConfigureAwait(false);
 }
}
