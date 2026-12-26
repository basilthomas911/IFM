using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Startup metadata writes stop at real InitialStart; later Read retains actual frame/DB guards.</summary>
public sealed class FinancialOwnedMetadataPolicy : IParameterAccessPolicy
{
 readonly FinancialOwnedSubject subject;readonly AttemptSupervisor owner;readonly SnapshotFinancialClock clock;readonly FinancialCausalWorkRegistry causal;readonly PreparedReadOnlySourceScope sources;readonly IFinancialOwnedWorkerControl control;
 public FinancialOwnedMetadataPolicy(FinancialOwnedSubject subject,AttemptSupervisor originalOwner,SnapshotFinancialClock actualClock,FinancialCausalWorkRegistry actualCausal,PreparedReadOnlySourceScope heldSources,IFinancialOwnedWorkerControl originalControl)
 {
  if(subject.RunId!=originalOwner.Identity.RunId||subject.ControlGeneration!=originalOwner.Identity.Generation||subject.RunId!=actualClock.RunId||subject.ClockGeneration!=actualClock.Generation||originalControl.RunId!=subject.RunId||originalControl.Generation!=subject.ControlGeneration||heldSources.Receipt.RunId!=subject.RunId||heldSources.Receipt.ControlGeneration!=subject.ControlGeneration||heldSources.Receipt.SourceGeneration!=subject.ClockGeneration||heldSources.Receipt.FinancialReady)throw new InvalidDataException("FINANCIAL.METADATA.EXACT_ORIGINAL_OWNED_SUBJECT_REQUIRED");
  actualCausal.RequireOriginalOwner(actualClock,originalOwner);heldSources.RequireCurrent();this.subject=subject;owner=originalOwner;clock=actualClock;causal=actualCausal;sources=heldSources;control=originalControl;
 }
 public void Demand(ParameterCapability capability)
 {
  if(capability is not(ParameterCapability.Read or ParameterCapability.Author or ParameterCapability.Publish or ParameterCapability.Assign))throw new UnauthorizedAccessException("FINANCIAL.METADATA.CAPABILITY_NOT_ADMITTED");
  var established=control.BusinessAdmissionEstablished;if(established&&capability!=ParameterCapability.Read)throw new UnauthorizedAccessException("FINANCIAL.METADATA.STARTUP_WRITES_CLOSED");
  control.RequireAsync(established?WorkerEpochEffect.DispatchEstablished:WorkerEpochEffect.Startup,established?owner.CleanupToken:owner.AdmissionToken).GetAwaiter().GetResult();
  if(established){owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();}else{owner.RequireAdmission();sources.RequireCurrent();}
  causal.RequireOriginalOwner(clock,owner);var frame=causal.CapturePendingWork();
  if(clock.ReplayFrameId is not{} id||id==Guid.Empty||frame.FrameId!=id||frame.Generation.RunId!=subject.RunId||frame.Generation.Generation!=subject.ControlGeneration||frame.OutstandingCausalWork<=0)throw new UnauthorizedAccessException("FINANCIAL.METADATA.ACTUAL_CURRENT_CAUSAL_FRAME_REQUIRED");
 }
}
