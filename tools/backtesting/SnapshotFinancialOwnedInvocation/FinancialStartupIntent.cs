using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public enum FinancialStartupIntentKind{PretradeOnly,PrepareThenActivate}
public sealed record FinancialStartupIntent(int Version,string Contract,FinancialOwnedSubject Subject,FinancialStartupIntentKind Kind,WorkerPinnedFile Package,WorkerPinnedFile Profile,WorkerPinnedFile Case,WorkerPinnedFile EffectPolicy,WorkerPinnedFile? LifecyclePolicy);
public sealed record FinancialLifecycleExecutionPolicy(int Version,string Contract,FinancialOwnedSubject Subject,WorkerPinnedFile Package,WorkerPinnedFile Profile,WorkerPinnedFile Case,WorkerPinnedFile EffectPolicy,Guid ControllerId,long ControllerEpoch,Guid StartOperationId);
public static class FinancialStartupIntentRules
{
 public static FinancialStartupIntent Require(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding binding)
 {var pin=e.StartupIntent??throw new InvalidDataException("FINANCIAL.STARTUP.EXPLICIT_PINNED_INTENT_REQUIRED");WorkerV2Files.Within(e.Worker.MutableDirectory,pin.Path);WorkerV2Files.Verify(pin);var i=WorkerV2Files.ReadJson<FinancialStartupIntent>(pin.Path,65536);RequireBindings(i,e);if(binding.ManifestSha256!=i.Profile.Sha256)throw new InvalidDataException("FINANCIAL.STARTUP.PROFILE_CHANGED");if(i.Kind==FinancialStartupIntentKind.PrepareThenActivate){WorkerV2Files.Within(e.Worker.MutableDirectory,i.LifecyclePolicy!.Path);WorkerV2Files.Verify(i.LifecyclePolicy);var p=WorkerV2Files.ReadJson<FinancialLifecycleExecutionPolicy>(i.LifecyclePolicy.Path,65536);if(p.Version!=1||p.Contract!="FinancialLifecycleExecutionPolicy.v1"||p.Subject!=e.Subject||p.Package!=e.AdapterPackage||p.Profile!=e.Worker.ProfileManifest||p.Case!=e.Worker.Case||p.EffectPolicy!=e.Worker.EffectPolicy||p.ControllerId!=e.Worker.ControllerId||p.ControllerEpoch!=e.Worker.ControllerEpoch||p.StartOperationId!=e.Worker.Subject.StartOperationId)throw new InvalidDataException("FINANCIAL.STARTUP.EXACT_REVIEWED_LIFECYCLE_POLICY_REQUIRED");}return i;}
 public static void RequireBindings(FinancialStartupIntent i,FinancialOwnedInvocationEnvelope e)
 {if(i.Version!=1||i.Contract!="FinancialStartupIntent.v1"||!Enum.IsDefined(i.Kind)||i.Subject!=e.Subject||i.Package!=e.AdapterPackage||i.Profile!=e.Worker.ProfileManifest||i.Case!=e.Worker.Case||i.EffectPolicy!=e.Worker.EffectPolicy||i.Kind==FinancialStartupIntentKind.PretradeOnly&&i.LifecyclePolicy is not null||i.Kind==FinancialStartupIntentKind.PrepareThenActivate&&i.LifecyclePolicy is null)throw new InvalidDataException("FINANCIAL.STARTUP.EXACT_IMMUTABLE_RUN_INTENT_REQUIRED");}
 public static void RequirePromotion(FinancialStartupIntentKind intent,bool qualified)
 {if(intent!=FinancialStartupIntentKind.PrepareThenActivate||!qualified)throw new InvalidOperationException("FINANCIAL.STARTUP.LIFECYCLE_PROMOTION_DENIED");}
}
