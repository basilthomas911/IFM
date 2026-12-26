using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
public sealed record PreparationControlManifest(int Version,string Contract,WorkerControllerFenceSubject Subject,Guid ControllerId,long ControllerEpoch,Guid WorkerToken,string ProtocolRoot,WorkerProcessIdentity ControllerProcess);
public sealed record PreparationComponentReady(int Version,string Contract,Guid RunId,long Generation,Guid WorkerToken,Guid ControllerId,long ControllerEpoch,int ProcessId,long StartedUtcTicks,string ImagePath,string ImageSha256,bool ActualMetadataActorsStarted,bool StrategyEvaluationPermitted);
/// <summary>Audit-component readiness only, never full application or financial readiness.</summary>
public sealed partial class PreparationComponentControl:IAsyncDisposable
{
 readonly PreparationControlManifest control;readonly WorkerReadOnlyControllerFence fence;readonly AttemptSupervisor owner;
 readonly CancellationTokenSource stopped=new();readonly ITimer timer;Exception? fault;
 public CancellationToken Stop=>stopped.Token;
 public PreparationComponentControl(WorkerPinnedFile pin,AttemptSupervisor owner,string mutableDirectory)
 {
  WorkerV2Files.Verify(pin);control=WorkerV2Files.ReadJson<PreparationControlManifest>(pin.Path,65536);this.owner=owner;
  if(control.Version!=1||control.Contract!="PreparationComponentControl.v1"||control.ControllerId==Guid.Empty||control.ControllerEpoch<1||control.WorkerToken==Guid.Empty||control.Subject.RunId!=owner.Identity.RunId||control.Subject.Generation!=owner.Identity.Generation||control.Subject.SubmittedRequestSha256!=owner.Identity.SubmittedRequestSha256||control.Subject.StartOperationId!=owner.Identity.StartOperationId)throw new InvalidDataException("NORMAL.CONTROL.EXACT_ATTEMPT_REQUIRED");
  WorkerV2Files.Within(mutableDirectory,control.ProtocolRoot);WorkerV2Files.RequireSafePath(control.ProtocolRoot);
  WorkerV2Files.WriteImmutable(At("child-ownership.json"),new{Contract="PreparationEarlyOwnership.v1",control.Subject,control.WorkerToken,control.ControllerId,control.ControllerEpoch,Actual=WorkerV2Files.CurrentProcess(),Readiness=false});
  if(!WorkerV2Files.AuthenticateProcess(control.ControllerProcess))throw new InvalidDataException("NORMAL.CONTROL.CONTROLLER_PROCESS_REQUIRED");
  fence=new(control.Subject);fence.RequireLaunch(control.ControllerEpoch,control.ControllerId);
  timer=owner.PhysicalTime.CreateTimer(_=>Poll(),null,TimeSpan.Zero,TimeSpan.FromMilliseconds(25));
 }
 string At(string name)=>WorkerV2Files.Within(control.ProtocolRoot,Path.Combine(control.ProtocolRoot,name));
 void Poll(){try{if(!WorkerV2Files.IsAlive(control.ControllerProcess))throw new InvalidOperationException("NORMAL.CONTROL.CONTROLLER_EXITED");fence.Require(control.ControllerEpoch,control.ControllerId);if(File.Exists(At("seal.json")))stopped.Cancel();}catch(Exception error){Interlocked.CompareExchange(ref fault,error,null);stopped.Cancel();}}
 public void RequireRunning(){if(fault is not null)throw new InvalidOperationException("NORMAL.CONTROL.FENCED",fault);stopped.Token.ThrowIfCancellationRequested();owner.RequireAdmission();fence.Require(control.ControllerEpoch,control.ControllerId,true);}
 public async ValueTask DisposeAsync(){await timer.DisposeAsync();stopped.Dispose();}
}
