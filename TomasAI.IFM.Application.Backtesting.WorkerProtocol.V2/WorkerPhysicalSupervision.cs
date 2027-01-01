using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed record WorkerSupervisionProgress(int Version,Guid RunId,long Generation,Guid WorkerToken,long ControllerEpoch,long Revision,string Phase,WorkerV2FinalCut? Cut);
/// <summary>Run-bound physical protection. No timer advances replay/business time.</summary>
public sealed class WorkerPhysicalSupervision:IDisposable
{
 readonly WorkerV2Invocation invocation;
 readonly ResourceWatchdog resources;
 readonly SupervisorEffectObserver effects;
 readonly IDisposable monitoring;
 readonly ITimer childMonitoring;
 readonly Dictionary<int,WorkerProcessIdentity> children=[];
 readonly Dictionary<int,object> childSamples=[];
 readonly object gate=new();
 long revision,lastWritten;
 bool hasWritten,cleanupPublished;
 WorkerV2FinalCut? lastCut;
 public AttemptSupervisor Owner{get;}
 public WorkerPhysicalSupervision(WorkerV2Invocation invocation,Action<SupervisionFailure> sealAdmission,TimeProvider? physicalTime=null)
 {
  this.invocation=invocation;
  var profilePin=invocation.SupervisionProfile??throw new InvalidDataException("WORKER.V2.SUPERVISION_PROFILE_REQUIRED");
  var identityPin=invocation.SupervisionIdentity??throw new InvalidDataException("WORKER.V2.SUPERVISION_ORIGIN_REQUIRED");
  WorkerV2Files.Verify(profilePin);WorkerV2Files.Verify(identityPin);
  var profile=SupervisionProfile.Read(WorkerV2Files.Read(profilePin.Path,1048576),profilePin.Sha256);
  var identity=WorkerV2Files.ReadJson<AttemptBudgetIdentity>(identityPin.Path,65536);
  if(identity.RunId!=invocation.RunId||identity.Generation!=invocation.Generation||identity.StartOperationId!=invocation.StartOperationId||identity.SubmittedRequestSha256!=invocation.SubmittedRequestSha256||identity.ProfileSha256!=profile.Sha256)throw new InvalidDataException("WORKER.V2.SUPERVISION_SUBJECT");
  Owner=new(profile,identity,sealAdmission,physicalTime);
  effects=new(Owner);
  if(Owner.Snapshot().Failure is null)Owner.EnterPhase("Startup");
  resources=new(Owner);
  var root=invocation.MutableDirectory;
  using var process=Process.GetCurrentProcess();
  monitoring=resources.BeginMonitoring(new(process.Id,process.StartTime.ToUniversalTime().Ticks),Path.Combine(root,"inputs"),root,Path.Combine(root,"originals"),Path.Combine(root,"tmp"),Path.Combine(root,"scratch"),physicalTime:physicalTime);
  childMonitoring=Owner.PhysicalTime.CreateTimer(_=>SampleChildren(),null,TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(1));
 }
 public void SuperviseProcess(WorkerProcessIdentity identity)
 {
  Owner.RequireAdmission();if(identity.ProcessId==Environment.ProcessId||!WorkerV2Files.AuthenticateProcess(identity))throw new InvalidDataException("SUPERVISION.CHILD_IDENTITY");
  lock(gate){if(children.Count>=8&&!children.ContainsKey(identity.ProcessId))throw new InvalidDataException("SUPERVISION.CHILD_COUNT");if(children.TryGetValue(identity.ProcessId,out var previous)&&previous!=identity)throw new InvalidDataException("SUPERVISION.CHILD_IDENTITY_CHANGED");children[identity.ProcessId]=identity;}
  SampleChildren();
 }
 void SampleChildren()
 {
  try
  {
   long bytes;
   lock(gate)
   {
    using var current=Process.GetCurrentProcess();bytes=current.PrivateMemorySize64;
    foreach(var identity in children.Values)
    {
     if(!WorkerV2Files.IsAlive(identity)){childSamples[identity.ProcessId]=new{Identity=identity,State="Exited",AtUtc=Owner.PhysicalTime.GetUtcNow()};continue;}
     try{using var process=Process.GetProcessById(identity.ProcessId);process.Refresh();bytes=checked(bytes+process.PrivateMemorySize64);childSamples[identity.ProcessId]=new{Identity=identity,State="ObservedLive",AtUtc=Owner.PhysicalTime.GetUtcNow(),process.PrivateMemorySize64,process.TotalProcessorTime};}
     catch(InvalidOperationException)when(!WorkerV2Files.IsAlive(identity)){}
    }
    }
   if(bytes>Owner.Profile.ProcessMemoryBytes)Owner.FailResource("SUPERVISION.OWNED_PROCESS_MEMORY");
  }
  catch(Exception e){Owner.FailResource("SUPERVISION.CHILD_OBSERVATION_FAILED:"+e.GetType().Name);}
 }
 public void BeginCleanupPhase()
 {
  lock(gate){if(cleanupPublished)return;Owner.BeginCleanup();cleanupPublished=true;Interlocked.Increment(ref revision);Publish(null,true);}
 }
 public void Phase(string phase)
 {
  Owner.EnterPhase(phase);Owner.ObserveProgress("LifecyclePhase",Interlocked.Increment(ref revision));Publish(null,true);
 }
 public void Observe(WorkerV2FinalCut cut)
 {
  lock(gate)
  {
   if(lastCut is{} previous&&(cut.BusinessUtc<previous.BusinessUtc||cut.FrameSequence<previous.FrameSequence||cut.NativeAcknowledgedSequence<previous.NativeAcknowledgedSequence))throw new InvalidDataException("WORKER.V2.SUPERVISION_PROGRESS_REGRESSION");
   if(lastCut is{} old&&cut.FrameSequence==old.FrameSequence&&cut.NativeAcknowledgedSequence==old.NativeAcknowledgedSequence&&cut.BusinessUtc==old.BusinessUtc)return;
   lastCut=cut;Interlocked.Increment(ref revision);
  }
  // A final cut remains observable after physical admission closes; observing it grants no new work.
  try{if(!Owner.Snapshot().AdmissionClosed)Owner.ObserveProgress("QuiescentFrame",Interlocked.Read(ref revision));}
  catch(SupervisionException)when(Owner.Snapshot().AdmissionClosed){}
  Publish(cut,false);
 }
 void Publish(WorkerV2FinalCut? cut,bool force)
 {
  lock(gate)
  {
   var now=Stopwatch.GetTimestamp();if(!force&&hasWritten&&Stopwatch.GetElapsedTime(lastWritten,now)<TimeSpan.FromSeconds(1))return;
   lastWritten=now;hasWritten=true;
   var path=Path.Combine(invocation.ProtocolDirectory,"supervision-progress.json");
   var temporary=Path.Combine(invocation.ProtocolDirectory,"supervision-progress-"+Guid.NewGuid().ToString("N")+".pending");
   var value=new WorkerSupervisionProgress(1,invocation.RunId,invocation.Generation,invocation.WorkerToken,invocation.ControllerEpoch,revision,Owner.Snapshot().Phase,cut??lastCut);
   using var effect=effects.Begin("worker-protocol",path,"write",mandatoryCleanup:Owner.Snapshot().AdmissionClosed);
   WorkerV2Files.RequireSafePath(path);
   try
   {
    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,FileOptions.WriteThrough)){JsonSerializer.Serialize(output,value,WorkerV2Files.Json);output.Flush(true);}
    File.Move(temporary,path,true);
   }
   finally{if(File.Exists(temporary))File.Delete(temporary);}
  }
 }
 public void Retain()
 {
  var path=Path.Combine(invocation.ProtocolDirectory,"supervision-final.json");
  using var effect=effects.Begin("worker-protocol",path,"write",mandatoryCleanup:true);
  lock(gate)if(!File.Exists(path))WorkerV2Files.WriteImmutable(path,new{Version=1,Snapshot=Owner.Snapshot(),Resource=resources.LastSample,resources.SampleFailures,Phases=Owner.Metrics.Phases(),Cache=Owner.Metrics.Cache(),Children=childSamples.Values.ToArray()});
 }
 public void Dispose(){try{Retain();}finally{monitoring.Dispose();childMonitoring.Dispose();Owner.Dispose();}}
}
