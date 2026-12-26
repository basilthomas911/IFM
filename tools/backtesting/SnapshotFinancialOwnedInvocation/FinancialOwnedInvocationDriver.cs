using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Real owned orchestration. The unchanged generic readiness gate still prevents financial activation.</summary>
public static class FinancialOwnedInvocationDriver
{
 public static async Task<FinancialOwnedJoinEvidence> RunAsync(WorkerPinnedFile envelopePin,SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,IWorkerEpochProtocol actualControl,Func<IFinancialOwnedRuntimeAdapters> createQualifiedAdapters,CancellationToken caller)
 {
  WorkerV2Files.Verify(envelopePin);var envelope=WorkerV2Files.ReadJson<FinancialOwnedInvocationEnvelope>(envelopePin.Path,1048576);FinancialOwnedEnvelope.Validate(envelope);FinancialResourceAssociation.Require(envelope);
  if(owner.Identity.RunId!=envelope.Subject.RunId||owner.Identity.Generation!=envelope.Subject.ControlGeneration||owner.Identity.StartOperationId!=envelope.Worker.Subject.StartOperationId||owner.Identity.ProfileSha256!=binding.Resources.Sha256||binding.ManifestSha256!=envelope.Worker.ProfileManifest.Sha256)throw new InvalidDataException("FINANCIAL.OWNED.ORIGINAL_BUDGET_REQUIRED");
  using var policyLease=FinancialEffectPolicyFileLease.Open(binding,envelope.Worker.EffectPolicy);
  FinancialStartupIntentRules.Require(envelope,binding); // BEFORE any adapter construction or physical effects.
  var protectionNative=await FinancialProtectionNativeResources.RequireAsync(envelope,binding,owner,caller).ConfigureAwait(false);
  var package=new SnapshotConsumedPackage(envelope.AdapterPackage,binding.Manifest.ProfileId,"BootstrapReady");
  return await new FinancialOwnedExecutionSession(envelope.Subject,envelope.Worker.MutableDirectory,owner,package,actualControl,createQualifiedAdapters,true,protectionNative).ExecuteAsync(caller);
 }
}
