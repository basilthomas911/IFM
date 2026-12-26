namespace Ifm.SnapshotNativeNormalRoot;
internal static class NativeSourceRootCleanup
{
 internal static async Task JoinStartupBeforeDisposalAsync(Task? startup,CancellationToken token)
 {
  if(startup is null)return;
  try{await startup.WaitAsync(token).ConfigureAwait(false);}
  catch when(startup.IsCompleted){_=startup.Exception;}
 }
}
