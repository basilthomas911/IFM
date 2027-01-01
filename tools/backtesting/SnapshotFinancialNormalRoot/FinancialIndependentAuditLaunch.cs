using System.Threading;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>The independent writer must not inherit a disposable source-frame AsyncLocal.
/// Original process protocol identity and the explicitly registered SQL permit remain unchanged.</summary>
internal static class FinancialIndependentAuditLaunch
{
 internal static Task Start(Func<CancellationToken,Task> actualStart,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(actualStart);
  if(ExecutionContext.IsFlowSuppressed())return actualStart(token);
  using var suppressed=ExecutionContext.SuppressFlow();
  return actualStart(token);
 }
}
