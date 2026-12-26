using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed record PresentationControlManifest(int Version,string Contract,WorkerControllerFenceSubject Subject,Guid ControllerId,long ControllerEpoch,Guid WorkerToken,string ProtocolRoot,WorkerProcessIdentity ControllerProcess);
public sealed record PresentationComponentReady(int Version,string Contract,Guid RunId,long Generation,Guid WorkerToken,Guid ControllerId,long ControllerEpoch,int ProcessId,long StartedUtcTicks,string ImagePath,string ImageSha256,bool ActualNormalQueryActorStarted,bool StrategyEvaluationPermitted);
public sealed class PresentationControl:IAsyncDisposable
{
 readonly PresentationControlManifest value;readonly WorkerReadOnlyControllerFence fence;readonly AttemptSupervisor owner;
 readonly CancellationTokenSource stop=new();readonly ITimer timer;readonly object controlSync=new();Exception? failure;
 public CancellationToken Stop=>stop.Token;
 public PresentationControl(WorkerPinnedFile pin,AttemptSupervisor owner,string mutable)
 {
  WorkerV2Files.Verify(pin);value=WorkerV2Files.ReadJson<PresentationControlManifest>(pin.Path,65536);this.owner=owner;
  if(value.Version!=1||value.Contract!="NormalPresentationComponentControl.v1"||value.ControllerId==Guid.Empty||value.ControllerEpoch<1||value.WorkerToken==Guid.Empty||value.Subject.RunId!=owner.Identity.RunId||value.Subject.Generation!=owner.Identity.Generation||value.Subject.StartOperationId!=owner.Identity.StartOperationId||value.Subject.SubmittedRequestSha256!=owner.Identity.SubmittedRequestSha256)throw new InvalidDataException("PRESENTATION.CONTROL.EXACT_SUBJECT_REQUIRED");
  WorkerV2Files.Within(mutable,value.ProtocolRoot);WorkerV2Files.RequireSafePath(value.ProtocolRoot);
  WorkerV2Files.WriteImmutable(Path.Combine(value.ProtocolRoot,"child-ownership.json"),new{Contract="NormalPresentationEarlyOwnership.v1",value.Subject,value.ControllerId,value.ControllerEpoch,value.WorkerToken,Actual=WorkerV2Files.CurrentProcess(),Readiness=false});
  if(!WorkerV2Files.AuthenticateProcess(value.ControllerProcess))throw new InvalidDataException("PRESENTATION.CONTROL.AUTHENTICATED_CONTROLLER_REQUIRED");
  fence=new(value.Subject);fence.RequireLaunch(value.ControllerEpoch,value.ControllerId);timer=owner.PhysicalTime.CreateTimer(_=>Poll(),null,TimeSpan.Zero,TimeSpan.FromMilliseconds(25));
 }
 void Poll(){lock(controlSync){try{if(!WorkerV2Files.IsAlive(value.ControllerProcess))throw new InvalidOperationException("PRESENTATION.CONTROL.CONTROLLER_EXITED");fence.Require(value.ControllerEpoch,value.ControllerId);if(File.Exists(Path.Combine(value.ProtocolRoot,"seal.json")))stop.Cancel();}catch(Exception e){Interlocked.CompareExchange(ref failure,e,null);stop.Cancel();}}}
 public void Require(){lock(controlSync){if(failure is not null)throw new InvalidOperationException("PRESENTATION.CONTROL.FENCED",failure);stop.Token.ThrowIfCancellationRequested();owner.RequireAdmission();fence.Require(value.ControllerEpoch,value.ControllerId,true);}}
 public void RequireStartup(){lock(controlSync){if(failure is not null)throw new InvalidOperationException("PRESENTATION.CONTROL.FENCED",failure);stop.Token.ThrowIfCancellationRequested();owner.RequireAdmission();fence.RequireLaunch(value.ControllerEpoch,value.ControllerId);}}
 public async Task WaitForRunningAsync(CancellationToken token){
  await owner.RunIoAsync(async ct=>{while(true){ct.ThrowIfCancellationRequested();lock(controlSync){if(failure is not null)throw new InvalidOperationException("PRESENTATION.CONTROL.FENCED",failure);stop.Token.ThrowIfCancellationRequested();owner.RequireAdmission();var state=fence.Require(value.ControllerEpoch,value.ControllerId);var at=state["Current"]!.AsObject();var phase=at["Phase"]?.GetValue<string>();if(phase=="Running"){Require();return true;}
    // Passive wait only: parent records Start completion before its separate Running commit.
    // This gap authorizes no startup, query or native effect.
    if(phase!="Launching"||at["OwnerEpoch"]?.GetValue<long>()!=value.ControllerEpoch||at["StartOperationId"]?.GetValue<Guid>()!=value.Subject.StartOperationId||at["UserStopRequested"]?.GetValue<bool>()==true||at["MandatoryFailure"] is not null||state["Effects"] is not System.Text.Json.Nodes.JsonArray effects||!effects.OfType<System.Text.Json.Nodes.JsonObject>().Any(e=>e["RunId"]?.GetValue<Guid>()==value.Subject.RunId&&e["Generation"]?.GetValue<long>()==value.Subject.Generation&&e["ControllerEpoch"]?.GetValue<long>()==value.ControllerEpoch&&e["Kind"]?.GetValue<string>()=="Start"&&e["Status"]?.GetValue<string>() is "Pending" or "Completed"))throw new InvalidDataException("PRESENTATION.CONTROL.RUNNING_TRANSITION_FENCED");
   }await Task.Delay(25,ct).ConfigureAwait(false);}},token).ConfigureAwait(false);
 }
 public void PublishQueryReady(){RequireStartup();var p=WorkerV2Files.CurrentProcess();WorkerV2Files.WriteImmutable(Path.Combine(value.ProtocolRoot,"audit-ready.json"),new PresentationComponentReady(1,"NormalPresentationComponentReady.v1",value.Subject.RunId,value.Subject.Generation,value.WorkerToken,value.ControllerId,value.ControllerEpoch,p.ProcessId,p.ProcessStartedUtcTicks,p.ExecutablePath,p.ExecutableSha256,true,false));}
 public string ProtocolRoot=>value.ProtocolRoot;
 public async ValueTask DisposeAsync(){await timer.DisposeAsync();stop.Dispose();}
}
