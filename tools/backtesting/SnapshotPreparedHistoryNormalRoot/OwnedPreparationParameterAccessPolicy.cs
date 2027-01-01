using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed class OwnedPreparationParameterAccessPolicy:IParameterAccessPolicy
{
 readonly AttemptSupervisor owner;readonly IMessageFrameClockIdentity identity;readonly IReplayPendingWorkDiagnostics work;readonly PreparedReadOnlySourceScope sources;readonly RuntimeBindingRequest request;
 public const string Policy="OwnedPrivateMetadata.ReadAuthorPublishAssign.v1";
 public OwnedPreparationParameterAccessPolicy(AttemptSupervisor originalOwner,TimeProvider actualClock,IReplayPendingWorkDiagnostics actualWork,PreparedReadOnlySourceScope heldSources,RuntimeBindingRequest actualRequest)
 {
  if(actualClock is not IMessageFrameClockIdentity i||actualWork is not IReplayClockBinding binding||!ReferenceEquals(binding.BusinessClock,actualClock)||originalOwner.Identity.RunId!=actualRequest.RunId||originalOwner.Identity.Generation!=actualRequest.Generation||i.RunId!=actualRequest.RunId||i.Generation is null||i.Generation==Guid.Empty||heldSources.Receipt.RunId!=actualRequest.RunId||heldSources.Receipt.ControlGeneration!=actualRequest.Generation||heldSources.Receipt.SourceGeneration!=i.Generation||heldSources.Receipt.FinancialReady)throw new InvalidDataException("PREPARATION.PARAMETERS.ORIGINAL_METADATA_OWNER_REQUIRED");
  _=actualRequest.Validate();heldSources.RequireCurrent();owner=originalOwner;identity=i;work=actualWork;sources=heldSources;request=actualRequest;
 }
 public void Demand(ParameterCapability capability)
 {
  if(capability is not(ParameterCapability.Read or ParameterCapability.Author or ParameterCapability.Publish or ParameterCapability.Assign))throw new UnauthorizedAccessException("PREPARATION.PARAMETERS.CAPABILITY_NOT_ADMITTED");
  owner.RequireAdmission();sources.RequireCurrent();var actual=work.CapturePendingWork();
  if(owner.Identity.RunId!=request.RunId||owner.Identity.Generation!=request.Generation||identity.RunId!=request.RunId||identity.Generation!=sources.Receipt.SourceGeneration||identity.ReplayFrameId is not{} frame||frame==Guid.Empty||actual.Generation.RunId!=request.RunId||actual.Generation.Generation!=request.Generation||actual.FrameId!=frame||actual.OutstandingCausalWork<=0)throw new UnauthorizedAccessException("PREPARATION.PARAMETERS.ACTUAL_CURRENT_METADATA_FRAME_REQUIRED");
 }
}
