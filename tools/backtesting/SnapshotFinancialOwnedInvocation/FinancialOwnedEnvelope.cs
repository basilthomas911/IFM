using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public sealed record FinancialOwnedSubject(Guid RunId,long ControlGeneration,Guid ClockGeneration,Guid SourceJournalEpoch,string SourceSessionId,string PortfolioId,string FundId,string AccountId,string Contract);
public sealed record FinancialOwnedInvocationEnvelope(int Version,string Contract,bool RootAdmitted,SnapshotWorkerInvocation Worker,FinancialOwnedSubject Subject,WorkerPinnedFile AdapterPackage,WorkerPinnedFile NativeRecipe,WorkerPinnedFile ProtectionRecipe,WorkerPinnedFile ClockAndCausalTape,WorkerPinnedFile FinancialResourceRecipe,WorkerPinnedFile AdapterQualification)
{[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public WorkerPinnedFile? CompositionRecipe{get;init;}[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public WorkerPinnedFile? StartupIntent{get;init;}};
public sealed record FinancialPreparedOwners(FinancialOwnedSubject Subject,WorkerProcessIdentity NativeProcess,Guid ActualProducerEpoch,WorkerPinnedFile ActualNativeReadiness,WorkerPinnedFile ActualClockOwnership,WorkerPinnedFile ActualProtectionAdmission,WorkerPinnedFile ActualFinancialScope)
{[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public WorkerPinnedFile? MaterializedCaseInputs{get;init;}[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public WorkerPinnedFile? PreparedTemplateInputs{get;init;}};
public sealed record FinancialSealedSourceCut(FinancialOwnedSubject Subject,WorkerV2FinalCut? Cut,WorkerPinnedFile ActualSealReceipt);
public sealed record FinancialCutReconciliation(FinancialOwnedSubject Subject,WorkerV2FinalCut Cut,decimal RemainingPosition,string[] PendingObligations,long UnconfirmedBrokerWrites,bool FinancialWritersJoined,WorkerPinnedFile ActualFinancialReadback)
{ public FinancialNativeDrainBoundary? ActualDrainBoundary { get; init; } }
public sealed record FinancialOwnedJoinEvidence(FinancialOwnedSubject Subject,bool EntriesSealed,bool FinancialReconciled,bool NativeStopped,bool PhysicalJoined,bool ResourcesRetained,string? Failure,SupervisionSnapshot Supervision,FinancialCutReconciliation? Reconciliation);
/// <summary>Implemented only by the separately qualified real native/clock/paper/broker/journal composition. Never a Ready flag.</summary>
public interface IFinancialOwnedRuntimeAdapters
{
 FinancialOwnedSubject Subject{get;}
 TomasAI.IFM.Application.Backtesting.CaseResources.CaseOwnedResourceObservationScope ObserveOwnedResources();
 Task<FinancialPreparedOwners> PrepareActualOwnersAsync(CancellationToken token);
 Task<WorkerPinnedFile> QualifyActualPreparedOwnersAsync(FinancialPreparedOwners actual,CancellationToken token)=>throw new NotSupportedException("FINANCIAL.STARTUP.ACTUAL_CURRENT_RUN_QUALIFICATION_REQUIRED");
 // This token seals new snapshot/opening work only. Actual native exit feed and protection remain owned under the cleanup scope until financial drain proves reconciliation.
 Task<WorkerV2FinalCut> RunActualLifecycleAsync(IWorkerEpochProtocol control,CancellationToken entryAdmission);
 Task<FinancialSealedSourceCut> SealEntryProducerAndReadActualCutAsync(CancellationToken token);
 Task RetainUnjoinedPhysicalLeaseAsync(FinancialPhysicalLease lease,CancellationToken token);
 Task SealNewEntriesAsync(WorkerV2FinalCut cut,CancellationToken token);
 Task<FinancialCutReconciliation> DrainExistingFinancialOwnersAsync(WorkerV2FinalCut cut,CancellationToken token);
 Task StopNativeAndClockAfterReconciliationAsync(CancellationToken token);
 Task RetainUnresolvedOriginalsAsync(string reason,CancellationToken token);
}
public static class FinancialOwnedEnvelope
{
 public static void Validate(FinancialOwnedInvocationEnvelope e)
 {
  var w=e.Worker;var s=e.Subject;
  if(e.Version!=1||e.Contract!="FinancialOwnedInvocation.v1"||!e.RootAdmitted||w.Contract!="CaseSnapshotWorker.v1"||s.RunId==Guid.Empty||s.RunId!=w.Subject.RunId||s.ControlGeneration!=w.Subject.Generation||s.ControlGeneration<=0||s.ClockGeneration==Guid.Empty||s.SourceJournalEpoch==Guid.Empty||new[]{s.SourceSessionId,s.PortfolioId,s.FundId,s.AccountId,s.Contract}.Any(string.IsNullOrWhiteSpace))throw new InvalidDataException("FINANCIAL.OWNED.EXACT_ADMITTED_SUBJECT_REQUIRED");
  foreach(var pin in new[]{w.WorkerAssembly,w.ProfileManifest,w.Case,w.EffectPolicy,w.Clock,w.Package,w.OriginalBudget,w.RuntimeBindings,w.Capability}){if(pin.Bytes is <1 or >33554432)throw new InvalidDataException("FINANCIAL.OWNED.PIN_BOUND");WorkerV2Files.Verify(pin);}
  if(e.AdapterPackage!=w.Package)throw new InvalidDataException("FINANCIAL.OWNED.EXACT_SEALED_WORKER_PACKAGE_REQUIRED");
  foreach(var pin in new[]{e.NativeRecipe,e.ProtectionRecipe,e.ClockAndCausalTape,e.FinancialResourceRecipe,e.AdapterQualification}.Concat(new[]{e.CompositionRecipe,e.StartupIntent}.OfType<WorkerPinnedFile>())){WorkerV2Files.Within(w.MutableDirectory,pin.Path);WorkerV2Files.Verify(pin);}
 }
 public static void RequireExistingFinancialProfileGate(SnapshotRuntimeProfileBinding binding,FinancialOwnedInvocationEnvelope e)=>FinancialRuntimeQualification.Require(binding,e,e.AdapterQualification,FinancialQualificationUse.ActiveRun);
 public static void RequireExistingFinancialProfileGate(SnapshotRuntimeProfileBinding binding)
 {
  if(!binding.Capability.AllowFinancialCommit||binding.Manifest.Profile!=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyProfile.ApplicationLifecycle)throw new InvalidDataException("FINANCIAL.OWNED.APPLICATION_LIFECYCLE_PROFILE_REQUIRED");
  // Intentionally retains the existing fail-closed gate until actual adapters are qualified.
  SnapshotRuntimeProfiles.RequireRuntimeReadiness(binding);
 }
}
public interface IFinancialOwnedWorkerControl:IWorkerEpochProtocol
{
 void RequireOriginalEnvelope(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding profile){FinancialOwnedEnvelope.Validate(e);RequireStartupQualification(profile);}
 void RequireStartupQualification(SnapshotRuntimeProfileBinding profile)=>FinancialOwnedEnvelope.RequireExistingFinancialProfileGate(profile);
 void BindActualPreparedOwners(FinancialPreparedOwners prepared);
 void BindActualRunQualification(WorkerPinnedFile actualReceipt)=>throw new NotSupportedException("FINANCIAL.STARTUP.ACTUAL_CURRENT_RUN_QUALIFICATION_REQUIRED");
 FinancialCapturedAction CaptureActualAction(Guid actionId,FinancialActualActionOriginReceipt origin,FinancialActualFinancialExport export)=>throw new NotSupportedException("FINANCIAL.CONTROL.MEMORY_CAPTURE_REQUIRED");
 FinancialCapturedActionBindingReceipt BindActualActionInputs(FinancialCapturedAction action)=>throw new NotSupportedException("FINANCIAL.CONTROL.MEMORY_BINDING_REQUIRED");
 FinancialActualActionBindingReceipt BindActualActionInputs(WorkerPinnedFile actualInputs)=>throw new NotSupportedException("FINANCIAL.CONTROL.ACTUAL_POST_ACK_ACTION_OWNER_REQUIRED");
 Task WaitForInitialStartAsync(CancellationToken token);
 ValueTask StopControlObservationAsync(CancellationToken token);
 void ObserveActualEntrySeal(FinancialSealedSourceCut seal)=>throw new NotSupportedException("FINANCIAL.CONTROL.ACTUAL_ENTRY_SEAL_OWNER_REQUIRED");
 void ObserveActualFinancialDrainBoundary(FinancialNativeDrainBoundary boundary)=>throw new NotSupportedException("FINANCIAL.CONTROL.ACTUAL_DRAIN_OWNER_REQUIRED");
}
