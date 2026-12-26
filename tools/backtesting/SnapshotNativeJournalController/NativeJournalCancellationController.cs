#if CALLER_CANCELLATION_PROBE
using Ifm.SnapshotNativeJournalCallerCancellation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotNativeJournalController;
public static class NativeJournalCancellationController
{
 public static async Task<NativeJournalCallerCancellationReceipt> ObserveDrivingAsync(AttemptSupervisor owner,CancellationTokenSource caller,Task actual,CancellationToken stop)
 {
  // Metadata startup progress is deliberately outside the acknowledgement threshold.
  while(owner.Snapshot().Phase!="SourceJournalDriving")
  {
   stop.ThrowIfCancellationRequested();
   if(actual.IsCompleted)throw new InvalidDataException("JOURNAL.CANCELLATION.SOURCE_COMPLETED_BEFORE_DRIVING");
   owner.RequireAdmission();
   await Task.WhenAny(actual,Task.Delay(5,stop)).ConfigureAwait(false);
  }
  return await NativeJournalCallerCancellation.ObserveAsync(owner,caller,actual,20,stop).ConfigureAwait(false);
 }
 public static async Task<(T Actual,NativeJournalCallerCancellationReceipt? Receipt,string? WatcherFailure)> AwaitActualAndWatcherAsync<T>(Task<T> actual,Task<NativeJournalCallerCancellationReceipt> watcher,CancellationTokenSource stop)
 {
  T value=default!;Exception? primary=null;NativeJournalCallerCancellationReceipt? receipt=null;string? failure=null;
  try{value=await actual.ConfigureAwait(false);}catch(Exception error){primary=error;}
  stop.Cancel();try{receipt=await watcher.ConfigureAwait(false);}catch(Exception error){failure=error.ToString();}
  if(primary is not null){if(failure is not null)primary.Data["JOURNAL.CANCELLATION.SECONDARY_WATCHER_FAILURE"]=failure;System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primary).Throw();}
  return(value,receipt,failure);
 }
 public static void RequireCancelledPartial(NativeJournalCallerCancellationReceipt? receipt,bool accepted,string? primary,string? cleanup,bool beforeComplete,bool afterComplete,bool financial,bool sameFinancialState)
 {
  if(receipt is not{CallerCancelled:true,ActualOperationCompletedBeforeThreshold:false,RequestedProgressDelta:20}||receipt.TriggeredProgressRevision-receipt.InitialProgressRevision<20||accepted||cleanup is not null||!beforeComplete||!afterComplete||financial||!sameFinancialState||primary is null||!(primary.StartsWith("System.OperationCanceledException:",StringComparison.Ordinal)||primary.StartsWith("System.Threading.Tasks.TaskCanceledException:",StringComparison.Ordinal)))
   throw new InvalidDataException("JOURNAL.CANCELLATION.ACTUAL_CANCELLED_PARTIAL_CLOSURE_REQUIRED");
 }
}
#endif
