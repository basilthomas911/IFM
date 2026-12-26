using Ifm.FinancialPretradeInfrastructure;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleOwner;
// Explicit separate owner admission; the existing pretrade admission alone cannot call this route.
public sealed record FinancialLifecycleOwnerAdmission(int Version,string Contract,WorkerPinnedFile InfrastructureAdmission,WorkerPinnedFile OwnerConfiguration,WorkerPinnedFile OwnerPackage,WorkerPinnedFile ChildPackage,WorkerPinnedFile Profile,WorkerPinnedFile Case,WorkerPinnedFile EffectPolicy,Guid StartOperationId,bool FinancialLifecycleAuthorized,bool SingleAttemptOnly);
public sealed record FinancialLifecycleInfrastructureInputs(int Version,string Contract,WorkerPinnedFile OwnerPackage,WorkerPinnedFile ChildPackage,WorkerPinnedFile Profile,WorkerPinnedFile Case,WorkerPinnedFile EffectPolicy,WorkerPinnedFile Clock,WorkerPinnedFile AdministrativeResources,WorkerPinnedFile StaticInputs,FinancialPretradeInfrastructurePins Infrastructure)
{
 public string NatsUrl {get;init;}="nats://127.0.0.1:14222";
}
public static class FinancialLifecycleOwnerAdmissionRules
{
 public static FinancialPretradeResourceProfile BuildResourceProfile(FinancialLifecycleInfrastructureInputs infrastructure,TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotRuntimeProfileBinding binding,string account,decimal cash)
 {var profile=new FinancialPretradeResourceProfile(binding,account,cash){NatsUrl=FinancialPretradeResourceProfile.ValidateNatsUrl(infrastructure.NatsUrl)};profile.Validate();return profile;}
 public static void Require(FinancialLifecycleOwnerAdmission a,FinancialLifecycleInfrastructureInputs infrastructure)
 {_=FinancialPretradeResourceProfile.ValidateNatsUrl(infrastructure.NatsUrl);if(a.Version!=1||a.Contract!="FinancialLifecycleOwnerAdmission.v1"||!a.FinancialLifecycleAuthorized||!a.SingleAttemptOnly||a.StartOperationId==Guid.Empty||infrastructure.Version!=1||infrastructure.Contract!="FinancialPretradeOwnerAdmission.v1"||a.OwnerPackage!=infrastructure.OwnerPackage||a.ChildPackage!=infrastructure.ChildPackage||a.Profile!=infrastructure.Profile||a.Case!=infrastructure.Case||a.EffectPolicy!=infrastructure.EffectPolicy)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXPLICIT_REVIEWED_OWNER_ADMISSION_REQUIRED");}
 public static void RequireConfiguration(FinancialLifecycleOwnerAdmission a,WorkerPinnedFile configuration){if(a.OwnerConfiguration!=configuration)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_FRESH_OWNER_CONFIGURATION_REQUIRED");}
 public static FinancialLifecycleExecutionPolicy BindExistingPolicy(FinancialLifecycleOwnerAdmission a,FinancialLifecycleInfrastructureInputs infrastructure,FinancialOwnedInvocationEnvelope e)
 {Require(a,infrastructure);if(!e.RootAdmitted||e.Subject.RunId!=e.Worker.Subject.RunId||e.Subject.ControlGeneration!=e.Worker.Subject.Generation||e.Worker.Subject.StartOperationId!=a.StartOperationId||e.AdapterPackage!=a.ChildPackage||e.Worker.Package!=a.ChildPackage||e.Worker.ProfileManifest!=a.Profile||e.Worker.Case!=a.Case||e.Worker.EffectPolicy!=a.EffectPolicy)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_NEW_ATTEMPT_POLICY_REQUIRED");return new(1,"FinancialLifecycleExecutionPolicy.v1",e.Subject,a.ChildPackage,a.Profile,a.Case,a.EffectPolicy,e.Worker.ControllerId,e.Worker.ControllerEpoch,a.StartOperationId);}
}


