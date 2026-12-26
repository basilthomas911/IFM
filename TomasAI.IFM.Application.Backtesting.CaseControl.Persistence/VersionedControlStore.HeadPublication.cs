using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public sealed record ControlHeadPublicationObservation(string TargetPath,string TemporaryPath,int Attempts,int ContentionFailures,string? ExceptionType,int? HResult,int? Win32Code,string Outcome,long ElapsedNanoseconds,int OriginalMutationBudgetMilliseconds=2000);
public sealed record ControlHeadPublicationMeasurements(long Publications,long Succeeded,long Failed,long Attempts,long ContentionFailures,long TotalElapsedNanoseconds,long MaximumElapsedNanoseconds,ControlHeadPublicationObservation? LastPublication,ControlHeadPublicationObservation? LastContention,ControlHeadPublicationObservation? LastFailure);
public sealed partial class VersionedControlStore
{
 ControlHeadPublicationObservation? headPublication;
 readonly object headObservationGate=new();long headCalls,headSucceeded,headFailed,headAttempts,headContentions,headElapsed,headMaximum;ControlHeadPublicationObservation? lastHeadContention,lastHeadFailure;
 public ControlHeadPublicationObservation? LastHeadPublication=>Volatile.Read(ref headPublication);
 public ControlHeadPublicationMeasurements HeadPublicationMeasurements{get{lock(headObservationGate)return new(headCalls,headSucceeded,headFailed,headAttempts,headContentions,headElapsed,headMaximum,headPublication,lastHeadContention,lastHeadFailure);}}
 byte[] ReadHeadBytes(string path)
 {
  using(MeasureReadStage(ControlReadStage.HeadPathValidation))ValidateCurrentDirectLeaf(path);FileStream opened;using(MeasureReadStage(ControlReadStage.HeadFileOpen))opened=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);using var stream=opened;
  using var read=MeasureReadStage(ControlReadStage.HeadBytesRead);if(stream.Length is <1 or >4096)throw new ControlStoreException("CONTROL.STORE.HEAD_BOUND");var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);return bytes;
 }
 void PublishHead(string temporary,string target,byte[] nextHead,byte[]? previousHead,string snapshotPath,string snapshotHash,Action? beforePublication)
 {
  var began=Stopwatch.GetTimestamp();var attempts=0;var contention=0;Exception? last=null;var outcome="Failed";
  try
  {
   var clock=mutationDeadline??throw new ControlStoreException("CONTROL.STORE.MUTATION_LOCK_REQUIRED");
   while(true)
   {
    try
    {
     RejectWritePath(temporary);RejectWritePath(target);
     if(Directory.Exists(target)||File.Exists(target)&&(File.GetAttributes(target)&FileAttributes.ReadOnly)!=0)throw new ControlStoreException("CONTROL.STORE.HEAD_NOT_REPLACEABLE");
     if(previousHead is null?File.Exists(target):!File.Exists(target)||!ReadHeadBytes(target).AsSpan().SequenceEqual(previousHead))throw new ControlStoreException("CONTROL.STORE.HEAD_CHANGED_DURING_PUBLICATION");
     if(!ReadBounded(temporary).AsSpan().SequenceEqual(nextHead)||StoreHash.Of(ReadBounded(snapshotPath))!=snapshotHash)throw new ControlStoreException("CONTROL.STORE.PUBLICATION_CONTENT_CHANGED");
     beforePublication?.Invoke();
     if(clock.Elapsed>=TimeSpan.FromSeconds(2))throw new ControlStoreException("CONTROL.STORE.HEAD_PUBLICATION_BUDGET");
     attempts++;File.Move(temporary,target,true);outcome="Published";return;
    }
    catch(Exception error)when(error is IOException or UnauthorizedAccessException)
    {
     last=error;var code=error.HResult&65535;
     // Win32 5 cannot identify the opener: it includes delete-sharing contention,
     // AV filters and permanent access denial. No ACL is changed and success still
     // requires the exact atomic rename to succeed under the original lock budget.
     if(!OperatingSystem.IsWindows()||code is not(5 or 32 or 33)||Directory.Exists(target)||File.Exists(target)&&(File.GetAttributes(target)&FileAttributes.ReadOnly)!=0)throw;
     contention++;if(clock.Elapsed>=TimeSpan.FromSeconds(2))throw new ControlStoreException("CONTROL.STORE.HEAD_PUBLICATION_CONTENDED");
     var remaining=TimeSpan.FromSeconds(2)-clock.Elapsed;Thread.Sleep((int)Math.Max(1,Math.Min(5,remaining.TotalMilliseconds)));
    }
   }
  }
  catch(Exception error){outcome=error is ControlStoreException known?known.Code:error.GetType().Name;if(last is null)last=error;throw;}
  finally{var observation=new ControlHeadPublicationObservation(target,temporary,attempts,contention,last?.GetType().FullName,last?.HResult,last is null?null:last.HResult&65535,outcome,checked(Stopwatch.GetElapsedTime(began).Ticks*100));lock(headObservationGate){headCalls++;if(outcome=="Published")headSucceeded++;else{headFailed++;lastHeadFailure=observation;}headAttempts+=attempts;headContentions+=contention;headElapsed+=observation.ElapsedNanoseconds;headMaximum=Math.Max(headMaximum,observation.ElapsedNanoseconds);if(contention>0)lastHeadContention=observation;Volatile.Write(ref headPublication,observation);}}
 }
}
