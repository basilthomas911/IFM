using System.Runtime.ExceptionServices;
namespace Ifm.SnapshotNativeMappingProbe;
public static class NativeMappingObservation
{
 public static async Task<T> AwaitSourceAsync<T>(Task<T> source,Action observe,CancellationToken watchdogCancellation,Func<Task<T>,Task<T>>? joinOriginal=null)
 {
  while(!source.IsCompleted){
   try{observe();await Task.Delay(100,watchdogCancellation).ConfigureAwait(false);}
   catch{if(source.IsCompleted)return await source.ConfigureAwait(false);if(joinOriginal is not null)return await joinOriginal(source).ConfigureAwait(false);throw;}
  }
  return await source.ConfigureAwait(false);
 }
 public static async Task<T> RunOwnedIoAsync<T>(TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor owner,Func<CancellationToken,Task<T>> work,Action<Task> retain,CancellationToken token)
 {
  Task<T>? original=null;
  try{return await owner.RunIoAsync(ct=>{original=work(ct);retain(original);return original;},token).ConfigureAwait(false);}
  catch{if(original is{IsFaulted:true})return await original.ConfigureAwait(false);throw;}
 }
 public static Exception? OriginalFault(Task? source)=>source is{IsFaulted:true}?source.Exception!.Flatten().InnerExceptions[0]:null;
}
