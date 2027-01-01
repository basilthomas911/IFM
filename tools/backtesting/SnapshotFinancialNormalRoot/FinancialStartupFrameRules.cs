using Ifm.SnapshotFinancialOwnedInvocation;
namespace Ifm.SnapshotFinancialNormalRoot;
public static class FinancialStartupFrameRules
{
 // Require(Startup), actual original owner admission and current causal root are checked by
 // the caller first. Closed entry admission before InitialStart is not a sealed Startup token.
 public static void RequireUnstartedOriginalStartup(IFinancialOwnedWorkerControl originalControl)
 {if(originalControl.BusinessAdmissionEstablished||originalControl.StartupCancellation.IsCancellationRequested)throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_STARTUP_ADMISSION_REQUIRED");}
}
