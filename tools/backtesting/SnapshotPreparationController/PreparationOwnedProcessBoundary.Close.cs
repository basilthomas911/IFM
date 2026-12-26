using Ifm.SnapshotNormalQualification;
using System.Globalization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
public sealed partial class PreparationOwnedProcessBoundary
{
 public async Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress at,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token)
 {
  Fence(at,"CloseAdmission");var child=Require(at);if(child.Closed is not null)return child.Closed;
  if(child.Identity is not null&&worker is not null&&child.Identity!=worker)throw new InvalidDataException("NORMAL.OWNER.WORKER_IDENTITY_CHANGED");
  var seal=Path.Combine(child.Protocol,"seal.json");if(!File.Exists(seal))WorkerV2Files.WriteImmutable(seal,new{Contract="PreparationSeal.v1",at.RunId,at.Generation,ControllerId=lease.ControllerId,ControllerEpoch=lease.Epoch,child.Token,Reason=reason.ToString()});
  if(child.Process is not null)
  {
   if(child.Actual is null||!child.Process.HasExited&&!WorkerV2Files.AuthenticateProcess(child.Actual))throw new InvalidDataException("NORMAL.OWNER.CHILD_AUTHENTICATION_REQUIRED");
   await child.Process.WaitForExitAsync(token);if(child.Stdout is not null)await child.Stdout.WaitAsync(token);if(child.Stderr is not null)await child.Stderr.WaitAsync(token);
   if(!File.Exists(child.Exit))WorkerV2Files.WriteImmutable(child.Exit,new{Contract="PreparationOsExit.v1",Actual=child.Actual,child.Process.ExitCode,Joined=true,ExitedUtc=DateTimeOffset.UtcNow});
  }
  await resources.RequireNoRuntimeSessionsAsync(at,"CloseAdmission",token);
  Fence(at,"CloseAdmission");var inputs=PreparationInputs.Read(admission.SourceArtifact,admission.InputRoot,component);
  var actual=await resources.InspectAsync(at,"CloseAdmission",inputs.Recipe,component.Limits,token,child.Actual??throw new InvalidDataException("PREPARATION.ACTUAL_JOINED_CHILD_REQUIRED"));Fence(at,"CloseAdmission");
  WorkerV2Files.WriteImmutable(Path.Combine(child.Protocol,"actual-after-join.json"),actual);
  ControlBusinessCut? cut=null;
  if(actual.Events.Length>0){var ns=inputs.Recipe.PreparationNs;cut=new(DateTimeOffset.UnixEpoch.AddTicks(ns/100),actual.Events.Max(s=>s.Revision),actual.Events.Length,"Preparation.OriginalSourceNs:"+ns.ToString(CultureInfo.InvariantCulture));}
  var proof=Pin(Path.Combine(child.Protocol,"actual-after-join.json"));
  return child.Closed=new(true,true,child.Identity,cut,[],proof.Sha256,actual.Events.Length>0);
 }
 public async Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress at,WorkerCloseReceipt closed,CancellationToken token)
 {
  Fence(at,"DrainAndJoin");var child=Require(at);
  if(!closed.Authenticated||!closed.AdmissionClosed||child.Closed?.FinalCut!=closed.FinalCut||child.Process is not null&&!child.Process.HasExited)throw new InvalidDataException("NORMAL.OWNER.ACTUAL_JOIN_REQUIRED");
  var actual=WorkerV2Files.ReadJson<PreparationAdministrativeObservation>(Path.Combine(child.Protocol,"actual-after-join.json"),component.Manifest.MaximumArtifactBytes);
  // Source observer is camel-case JSON; the preservation owner below uses the owning codec.
  child.Preserved=await PreserveAsync(at,child,token);Fence(at,"DrainAndJoin");
  return new(true,closed.FinalCut,ControlReconciliation.NotRequired,true,!actual.Complete||actual.HasFinancialEffects,[],child.Preserved.ManifestSha256);
 }
 public async Task ResetFreshAsync(ControlAttemptAddress at,CancellationToken token)
 {Fence(at,"ResetFresh");var child=Require(at);await resources.RetireAsync(at,child.Preserved??throw new InvalidDataException("NORMAL.OWNER.ORIGINALS_REQUIRED"),token);Fence(at,"ResetFresh");}
 public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress at,ControlledWorkerIdentity? recorded,CancellationToken token)
 {
  Fence(at,"AuthenticateExisting");var child=DiscoverExisting(at);if(recorded is not null&&recorded!=child.Identity)throw new InvalidDataException("NORMAL.OWNER.RECOVERY_IDENTITY_CHANGED");
  if(child.Process is not null&&!child.Process.HasExited&&(child.Actual is null||!WorkerV2Files.AuthenticateProcess(child.Actual)))throw new InvalidDataException("NORMAL.OWNER.RECOVERY_PROCESS_UNPROVEN");
  var path=Path.Combine(child.Protocol,"recovery-fence-"+lease.Epoch+".json");WorkerV2Files.WriteImmutable(path,new{Contract="PreparationRecoveryFence.v1",at.RunId,at.Generation,lease.ControllerId,lease.Epoch,OriginalWorker=child.Identity,ExistingProcessOnly=true});
  return Task.FromResult(new WorkerRecoveryReceipt(true,true,child.Identity,Pin(path).Sha256));
 }
}
