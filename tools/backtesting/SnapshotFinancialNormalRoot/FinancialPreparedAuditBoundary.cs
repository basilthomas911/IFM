using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>At most one recorded group can remain outstanding. No executable work or financial write is retried.</summary>
public static class FinancialPreparedAuditBoundary
{
 public static async Task BeforeGroupAsync(Func<CancellationToken,Task<EsDailyAuditSinkStatus>> drain,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(drain);token.ThrowIfCancellationRequested();
  var status=await drain(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
  if(!status.Accepting||status.RetainedItems!=0||status.ActiveAppends!=0||status.UnjoinedAppends!=0||status.Dropped!=0||status.AppendUnconfirmed!=0||status.DeliveryUnconfirmed!=0)
   throw new InvalidOperationException("FINANCIAL.AUDIT.PREVIOUS_GROUP_NOT_DURABLY_DRAINED");
 }
}
