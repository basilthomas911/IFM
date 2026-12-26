using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotNativeJournalOwner;
/// <summary>Reserve the SAME deferred physical task before any cleanup delegate can start.
/// Nested closed-root shutdown borrows its original token instead of adding wrapper effects.</summary>
public static class NativeJournalSingleCleanup
{
 public static async Task<T> RunAsync<T>(AttemptSupervisor original,Func<CancellationToken,Task<T>> action)
 {
  original.BeginCleanup();
  if(original.Snapshot().UnjoinedEffects>=original.Profile.InFlight)throw new SupervisionException("SUPERVISION.INFLIGHT_BOUND");
  var admitted=new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
  async Task<T> Physical(){var token=await admitted.Task.ConfigureAwait(false);return await action(token).ConfigureAwait(false);}
  var physical=Physical();
  try{original.TrackEstablishedEffect(physical);}
  catch{admitted.TrySetCanceled();throw;}
  return await original.RunCleanupAsync(token=>{admitted.SetResult(token);return physical;}).ConfigureAwait(false);
 }
}
