using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Entry cancellation never substitutes for actual financial reconciliation or authorizes native/resource retirement.</summary>
public static class FinancialFinalizationSequence
{
 public static Task<FinancialOwnedJoinEvidence> CloseAndJoinAsync(FinancialOwnedSubject subject,AttemptSupervisor owner,IFinancialOwnedRuntimeAdapters adapters,FinancialSealedSourceCut seal,Guid actualProducerEpoch,string? primary=null,Func<ValueTask>? stopPhysicalMonitoring=null)
 {
  if(seal.Subject!=subject||seal.Cut is null||actualProducerEpoch==Guid.Empty)throw new InvalidDataException("FINANCIAL.OWNED.AUTHENTIC_ENTRY_SEAL_REQUIRED");WorkerV2Files.Verify(seal.ActualSealReceipt);
  return CloseCoreAsync(subject,owner,adapters,seal.Cut,primary,stopPhysicalMonitoring,seal,actualProducerEpoch);
 }
 public static Task<FinancialOwnedJoinEvidence> CloseAndJoinAsync(FinancialOwnedSubject subject,AttemptSupervisor owner,IFinancialOwnedRuntimeAdapters adapters,WorkerV2FinalCut cut,string? primary=null,Func<ValueTask>? stopPhysicalMonitoring=null)=>CloseCoreAsync(subject,owner,adapters,cut,primary,stopPhysicalMonitoring,null,Guid.Empty);
 static async Task<FinancialOwnedJoinEvidence> CloseCoreAsync(FinancialOwnedSubject subject,AttemptSupervisor owner,IFinancialOwnedRuntimeAdapters adapters,WorkerV2FinalCut cut,string? primary,Func<ValueTask>? stopPhysicalMonitoring,FinancialSealedSourceCut? actualEntrySeal,Guid actualProducerEpoch)
 {
  if(adapters.Subject!=subject||owner.Identity.RunId!=subject.RunId||owner.Identity.Generation!=subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.OWNED.FINALIZER_SUBJECT");
  owner.SealAdmission("FINANCIAL.OWNED.ENTRY_CLOSED");bool sealedEntries=false,reconciled=false,nativeStopped=false,joined=false;string? failure=primary;FinancialCutReconciliation? actual=null;
  try{
   await owner.RunCleanupAsync(async ct=>{await adapters.SealNewEntriesAsync(cut,ct);sealedEntries=true;return true;});
   actual=await owner.RunCleanupAsync(ct=>adapters.DrainExistingFinancialOwnersAsync(cut,ct));
   if(actualEntrySeal is not null)FinancialReconciliationReadbackRules.Require(subject,actualProducerEpoch,actualEntrySeal,actual);else WorkerV2Files.Verify(actual.ActualFinancialReadback);
   if(actual.Subject!=subject||!JsonSerializer.SerializeToUtf8Bytes(actual.Cut,WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(cut,WorkerV2Files.Json))||actual.RemainingPosition!=0||actual.PendingObligations.Length!=0||actual.UnconfirmedBrokerWrites!=0||!actual.FinancialWritersJoined)throw new InvalidDataException("FINANCIAL.OWNED.ACTUAL_RECONCILIATION_REQUIRED");
   reconciled=true;
   // Reconciliation proves financial owners are flat and joined. Stop AND join the
   // required-alive sampler before deliberately stopping its authenticated native child.
   if(stopPhysicalMonitoring is not null)await stopPhysicalMonitoring();
   await owner.RunCleanupAsync(async ct=>{await adapters.StopNativeAndClockAfterReconciliationAsync(ct);nativeStopped=true;return true;});
  }catch(Exception error){failure=(failure is null?"":failure+"\n")+error.ToString();}
  if(!reconciled||!nativeStopped){try{await owner.RunCleanupAsync(async ct=>{await adapters.RetainUnresolvedOriginalsAsync(failure??"Unresolved financial owners",ct);return true;});}catch(Exception error){failure+="\nRetention: "+error;}}
  try{if(stopPhysicalMonitoring is not null)await stopPhysicalMonitoring();}catch(Exception error){failure+="\nMonitorStop: "+error;}
  joined=await owner.JoinAsync(CancellationToken.None);
  if(!joined||owner.Snapshot() is{Failure:not null} or{UntrackedPhysicalEffects:true} or{CompletedFaultedEffects:>0} or{UnjoinedEffects:>0} or{OwnedExpectedWaits:>0})failure??="FINANCIAL.OWNED.PHYSICAL_NOT_CLEAN";
  return new(subject,sealedEntries,reconciled,nativeStopped,joined,!reconciled||!nativeStopped||!joined,failure,owner.Snapshot(),actual);
 }
}

