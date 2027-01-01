using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Owned setup permission only. Never admits a strategy frame, order, or lifecycle.</summary>
public sealed class FinancialPretradeAdmission:IDisposable
{
 public FinancialStartupIntentKind Intent{get;}
 readonly FinancialEffectPolicyFileLease policyLease;readonly SnapshotConsumedPackage package; readonly FinancialOwnedSubject subject; readonly string profileHash; bool disposed;
 private FinancialPretradeAdmission(FinancialOwnedSubject subject,string profileHash,SnapshotConsumedPackage package,FinancialStartupIntentKind intent,FinancialEffectPolicyFileLease policyLease){this.policyLease=policyLease;Intent=intent;this.subject=subject;this.profileHash=profileHash;this.package=package;}
 public static FinancialPretradeAdmission Open(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding binding)
 {
  FinancialOwnedEnvelope.Validate(envelope);var intent=FinancialStartupIntentRules.Require(envelope,binding);
  if(binding.Manifest.Profile!=EsDailyProfile.ApplicationLifecycle||!binding.Capability.AllowFinancialCommit||binding.ManifestSha256!=envelope.Worker.ProfileManifest.Sha256)throw new InvalidDataException("FINANCIAL.PRETRADE.EXACT_PROFILE_REQUIRED");
  // BootstrapReady qualifies immutable infrastructure, not financial behavior or trading permission.
  var policyLease=FinancialEffectPolicyFileLease.Open(binding,envelope.Worker.EffectPolicy);
  SnapshotConsumedPackage? held=null;
  try{held=new SnapshotConsumedPackage(envelope.AdapterPackage,binding.Manifest.ProfileId,"BootstrapReady");held.RequireLoadedOwner(typeof(FinancialPretradeAdmission).Assembly);return new(envelope.Subject,binding.ManifestSha256,held,intent.Kind,policyLease);}catch{held?.Dispose();policyLease.Dispose();throw;}
 }
 public void Require(FinancialOwnedSubject actual,SnapshotRuntimeProfileBinding binding)
 {ObjectDisposedException.ThrowIf(disposed,this);if(actual!=subject||binding.ManifestSha256!=profileHash)throw new InvalidDataException("FINANCIAL.PRETRADE.ORIGINAL_SUBJECT_PROFILE_REQUIRED");}
 public void RequireEffect(WorkerEpochEffect effect){ObjectDisposedException.ThrowIf(disposed,this);RequireSetupEffect(effect);}
 public static void RequireSetupEffect(WorkerEpochEffect effect)
 {if(effect is not(WorkerEpochEffect.Startup or WorkerEpochEffect.ReadSource or WorkerEpochEffect.AdvanceClock or WorkerEpochEffect.PrepareHistory or WorkerEpochEffect.PublishReadiness or WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown))throw new InvalidOperationException("FINANCIAL.PRETRADE.ENTRY_AND_ORDER_EFFECT_DENIED");}
 public void Dispose(){if(disposed)return;disposed=true;package.Dispose();policyLease.Dispose();}
}
