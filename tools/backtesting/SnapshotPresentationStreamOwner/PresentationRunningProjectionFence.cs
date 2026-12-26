using System.Text.Json;
using System.Text.Json.Serialization;
using Ifm.SnapshotPresentationProjectionStaging;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotPresentationStreamOwner;
/// <summary>Only the declared readonly-presentation original-row restoration. It grants no
/// worker/strategy/financial effect and never reopens a completed generic Prepare intent.</summary>
internal sealed class PresentationRunningProjectionFence(VersionedControlStore store,ControlStoreOwnerLease lease,ControlAttemptAddress at,AttemptSupervisor owner):IRecordedProjectionStagingFence
{
 static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
 public void Require()
 {
  owner.RequireAdmission();var snapshot=store.ReadCurrent(lease);var state=snapshot.State.Deserialize<CaseControlState>(Json)??throw new InvalidDataException("PRESENTATION.STREAM.CURRENT_CONTROL_STATE_REQUIRED");var actual=state.Current;
  if(owner.Identity.RunId!=at.RunId||owner.Identity.Generation!=at.Generation||snapshot.Epoch!=lease.Epoch||at.OwnerEpoch!=lease.Epoch||state.Version!=2||actual is null||actual.RunId!=at.RunId||actual.Generation!=at.Generation||actual.OwnerEpoch!=lease.Epoch||actual.SubmittedRequestSha256!=at.SubmittedRequestSha256||actual.ResolvedCaseSha256!=at.ResolvedCaseSha256||actual.StartOperationId!=owner.Identity.StartOperationId||actual.Phase!=ControlPhase.Running||actual.AdmissionClosed||actual.UserStopRequested||actual.MandatoryFailure is not null)throw new InvalidDataException("PRESENTATION.STREAM.PROJECTION_OWNER_OR_ADMISSION_FENCED");
 }
}
