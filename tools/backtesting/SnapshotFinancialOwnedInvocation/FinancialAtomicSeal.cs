using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
internal sealed record FinancialSealedJoin(FinancialSealedSourceCut Seal,string? JoinFailure);
internal static class FinancialAtomicSeal
{
 internal static async Task<FinancialSealedJoin> SealAndJoinEstablishedAsync(FinancialOwnedSubject subject,AttemptSupervisor owner,IFinancialOwnedRuntimeAdapters adapters,Task? established)
 {
  var cut=await owner.RunCleanupAsync(ct=>adapters.SealEntryProducerAndReadActualCutAsync(ct));WorkerV2Files.Verify(cut.ActualSealReceipt);
  if(cut.Subject!=subject)throw new InvalidDataException("FINANCIAL.OWNED.ATOMIC_SEAL_SUBJECT");string? failure=null;
  if(established is not null)try{await owner.RunCleanupAsync(async ct=>{await established.WaitAsync(ct);return true;});}catch(Exception error){failure=error.ToString();}
  return new(cut,failure);
 }
}
