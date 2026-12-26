using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace Ifm.SnapshotFinancialPretradeChild;

/// <summary>Bounded observation of the existing access ledger; never reopens or completes admission.</summary>
public static class FinancialStartupAccessFailure
{
 public static FinancialStartupAccessFailureEvidence Capture(CaseAccessSession access)
 {
  var actual=access.Snapshot();
  var receipts=actual.OriginalReceipts.Where(r=>r.Kind is "Denied" or "Failed" or "CleanupFailed").OrderBy(r=>r.Sequence).ToArray();
  var counters=actual.Counters.Where(c=>c.Failed>0||c.Denied>0).ToArray();
  return new FinancialStartupAccessFailureEvidence("FinancialStartupAccessFailure.v1",actual.Subject,actual.PolicySha256,actual.Sealed,actual.Faulted,actual.FaultCode,actual.TotalChecks,actual.OriginalReceipts.Length,actual.Counters.Length,receipts.Length,counters.Length,receipts.Take(32).ToArray(),counters.Take(32).ToArray(),receipts.Length>32,counters.Length>32,false,false);
 }
}
public sealed record FinancialStartupAccessFailureEvidence(string Contract,CaseAccessSubject Subject,string PolicySha256,bool AdmissionSealed,bool Faulted,string? OriginalFaultCode,long TotalChecks,int OriginalReceiptCount,int OriginalCounterCount,int FailureReceiptCount,int FailureCounterCount,CaseAccessReceipt[] FirstFailureReceipts,CaseAccessCounter[] FailureCounters,bool FailureReceiptsTruncated,bool FailureCountersTruncated,bool CompleteNormalEffectCoverageClaimed,bool FinancialAuthorityInferred);
