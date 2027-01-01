using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Only a real entry handoff must synchronously confirm this group's audit.
/// Non-entry groups remain in the same bounded writer and drain at the existing next-group,
/// native-frame and final boundaries, so an exit's next matching quote is not held here.</summary>
public static class FinancialTypedAuditHandoffBoundary
{
 public static bool RequiresHandoff(EsDailyOperatorResult result)=>result.Operator==EsDailyOperator.RiskManagement&&
  result.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&result.BusinessDecision==EsDailyBusinessDecision.RiskApproved;
 public static async Task<bool> DrainBeforeHandoffAsync(IReadOnlyList<EsDailyOperatorResult> decisions,
  Func<CancellationToken,Task<EsDailyAuditSinkStatus>> drain,Action noteAuditFailure,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(decisions);ArgumentNullException.ThrowIfNull(drain);ArgumentNullException.ThrowIfNull(noteAuditFailure);
  token.ThrowIfCancellationRequested();
  if(!decisions.Any(RequiresHandoff))return false;
  var status=await drain(token).ConfigureAwait(false);
  if(status.Dropped!=0||status.AppendUnconfirmed!=0||status.DeliveryUnconfirmed!=0||status.UnjoinedAppends!=0)
   {noteAuditFailure();throw new InvalidOperationException("FINANCIAL.TYPED.AUDIT_UNCONFIRMED_NO_HANDOFF");}
  return true;
 }
 public static string DescribeBoundary(bool performed)=>performed?"AfterApprovedTypedGroupBeforeFinancialHandoff":"BeforeNextGroupAndFinalShutdown";
}
