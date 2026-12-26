using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleLaunch;
public static class FinancialLifecycleControlRules
{
 public static void RequireReply(FinancialOwnedInvocationEnvelope e,FinancialOwnedControlReply r,Guid operation,string status,bool entriesClosed,bool? businessAdmitted)
 {var w=e.Worker;if(r.Version!=1||r.Contract!="FinancialOwnedWorker.v1"||r.RunId!=e.Subject.RunId||r.Generation!=e.Subject.ControlGeneration||r.WorkerToken!=w.WorkerToken||r.OperationId!=operation||r.ControllerEpoch!=w.ControllerEpoch||r.Status!=status||r.EntriesClosed!=entriesClosed||businessAdmitted is{} expected&&r.BusinessAdmitted!=expected||!r.FinancialOwnersBound||r.PackageSha256!=e.AdapterPackage.Sha256||r.ProfileSha256!=w.ProfileManifest.Sha256)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_ORIGINAL_REPLY_REQUIRED");}
 public static void RequireInitialStart(ControlAttempt a,FinancialOwnedInvocationEnvelope e,FinancialOwnedControlReply r)
 {var w=e.Worker;if(a.RunId!=e.Subject.RunId||a.Generation!=e.Subject.ControlGeneration||a.OwnerEpoch!=w.ControllerEpoch||a.StartOperationId!=w.Subject.StartOperationId||a.SubmittedRequestSha256!=w.Subject.SubmittedRequestSha256||a.ResolvedCaseSha256!=w.Subject.ResolvedCaseSha256||a.Phase!=ControlPhase.Running||a.AdmissionClosed||a.UserStopRequested||r.Version!=1||r.Contract!="FinancialOwnedWorker.v1"||r.RunId!=a.RunId||r.Generation!=a.Generation||r.WorkerToken!=w.WorkerToken||r.OperationId!=w.Subject.StartOperationId||r.ControllerEpoch!=w.ControllerEpoch||r.Status!="FinancialOwnersBound_TradeReadinessNotInferred"||r.BusinessAdmitted||!r.EntriesClosed||!r.FinancialOwnersBound||r.PackageSha256!=e.AdapterPackage.Sha256||r.ProfileSha256!=w.ProfileManifest.Sha256)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_RUNNING_CURRENT_READINESS_REQUIRED");}
 public static void RequireExecutable(FinancialOwnedInvocationEnvelope e,WorkerPinnedFile executable)
 {WorkerV2Files.Verify(executable);var profile=FinancialLifecycleLaunchRules.Profile(e);using var package=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackage(e.AdapterPackage,profile.Manifest.ProfileId,"BootstrapReady");if(!package.Manifest.Files.Contains(executable)||!package.Manifest.Files.Contains(e.Worker.WorkerAssembly))throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_SEALED_EXECUTABLE_REQUIRED");}
}
