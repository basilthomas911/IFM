using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotNativeJournalCallerCancellation;
public sealed record NativeJournalCallerCancellationReceipt(string Schema,Guid RunId,long Generation,long InitialProgressRevision,long TriggeredProgressRevision,int RequestedProgressDelta,bool CallerCancelled,bool ActualOperationCompletedBeforeThreshold,string Outcome);
/// <summary>Diagnostic cancellation only. Does not close the original cleanup token, inject a business failure,
/// reset progress or extend any original physical deadline. Actual source/join/retirement are independent proofs.</summary>
public static class NativeJournalCallerCancellation
{
 public static async Task<NativeJournalCallerCancellationReceipt> ObserveAsync(AttemptSupervisor original,CancellationTokenSource existingCaller,Task actualSourceOperation,int acknowledgementProgressDelta=20,CancellationToken monitorStop=default)
 {
  if(acknowledgementProgressDelta is <1 or >1710||original.Identity.RunId is not{} run||original.Identity.Generation is not{} generation||existingCaller.IsCancellationRequested)throw new InvalidDataException("NATIVE.JOURNAL.CANCELLATION_PROBE_SCOPE");
  var baseline=original.Snapshot().ProgressRevision;
  while(true)
  {
   monitorStop.ThrowIfCancellationRequested();var current=original.Snapshot();
   if(current.Identity.RunId!=run||current.Identity.Generation!=generation||current.ProgressRevision<baseline)throw new InvalidDataException("NATIVE.JOURNAL.CANCELLATION_PROBE_OWNER_CHANGED");
   if(current.ProgressRevision-baseline>=acknowledgementProgressDelta){await existingCaller.CancelAsync().ConfigureAwait(false);return new("NativeJournalCallerCancellation.v1",run,generation,baseline,current.ProgressRevision,acknowledgementProgressDelta,true,false,"CallerCancellationRequested_NotFullSourceAcceptance");}
   if(actualSourceOperation.IsCompleted)return new("NativeJournalCallerCancellation.v1",run,generation,baseline,current.ProgressRevision,acknowledgementProgressDelta,false,true,"OriginalSourceCompletedBeforeCancellationThreshold_NotQualified");
   if(current.Failure is not null||current.AdmissionClosed)throw new InvalidOperationException("NATIVE.JOURNAL.CANCELLATION_PROBE_ORIGINAL_OWNER_CLOSED");
   await Task.WhenAny(actualSourceOperation,Task.Delay(5,monitorStop)).ConfigureAwait(false);
  }
 }
}
