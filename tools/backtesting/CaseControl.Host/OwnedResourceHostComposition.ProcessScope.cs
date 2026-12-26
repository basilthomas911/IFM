using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
/// <summary>Read-only ownership authentication for sampled aggregate memory. No arbitrary marker PID is adopted.</summary>
public sealed class AuthenticatedOwnedProcessScope:IDisposable
{
 public sealed record ProcessObservation(WorkerProcessIdentity Identity,string State);
 readonly List<ProcessObservation> lastObserved=[];public IReadOnlyList<ProcessObservation> Snapshot(){lock(gate)return lastObserved.ToArray();}
 readonly Dictionary<Guid,WorkerProgressGate> progressGates=[];
 readonly object gate=new();readonly Dictionary<string,string> observed=new(StringComparer.OrdinalIgnoreCase);readonly Func<WorkerProcessIdentity,bool> live;
 public AuthenticatedOwnedProcessScope(){live=AuthenticateLive;}
 public AuthenticatedOwnedProcessScope(Func<WorkerProcessIdentity,bool> authenticateLive)=>live=authenticateLive;
 bool AuthenticateLive(WorkerProcessIdentity expected)
 {
  try{using var process=Process.GetProcessById(expected.ProcessId);if(process.HasExited)return false;if(process.StartTime.ToUniversalTime().Ticks!=expected.ProcessStartedUtcTicks||!Path.GetFullPath(process.MainModule?.FileName??string.Empty).Equals(Path.GetFullPath(expected.ExecutablePath),StringComparison.OrdinalIgnoreCase))throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PID_REUSED_OR_CHANGED");HoldImage(expected);return true;}
  catch(ArgumentException){return false;}catch(InvalidOperationException error)when(error is not SupervisionException){return false;}
 }
 readonly Dictionary<string,(WorkerPinnedFile Pin,FileStream Lease)> pins=new(StringComparer.OrdinalIgnoreCase);readonly Dictionary<string,WorkerPinnedFile> nativePrograms=new(StringComparer.OrdinalIgnoreCase);bool disposed;long verifiedBytes;
 public sealed record PinCacheSnapshot(int Files,long VerifiedBytes,bool Disposed);
 public PinCacheSnapshot CapturePinCache(){lock(gate)return new(pins.Count,verifiedBytes,disposed);}
 FileStream HoldPin(WorkerPinnedFile pin)
 {
  ObjectDisposedException.ThrowIf(disposed,this);var canonical=Path.GetFullPath(pin.Path);if(pins.TryGetValue(canonical,out var prior)){if(prior.Pin.Bytes!=pin.Bytes||prior.Pin.Sha256!=pin.Sha256)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_CONFLICTING_PIN");return prior.Lease;}
  if(pin.Bytes<1||pin.Bytes>512L*1024*1024||pin.Sha256.Length!=64||!pin.Sha256.All(char.IsAsciiHexDigitLower))throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PIN_BOUNDS");WorkerV2Files.RequireSafePath(canonical);var lease=new FileStream(canonical,FileMode.Open,FileAccess.Read,FileShare.Read);
  try{if(lease.Length!=pin.Bytes||Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(lease))!=pin.Sha256)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PIN_CHANGED");pins.Add(canonical,(pin with{Path=canonical},lease));verifiedBytes=checked(verifiedBytes+pin.Bytes);return lease;}catch{lease.Dispose();throw;}
 }
 void HoldImage(WorkerProcessIdentity expected)
 {
  var path=Path.GetFullPath(expected.ExecutablePath);if(pins.TryGetValue(path,out var prior)){if(prior.Pin.Sha256!=expected.ExecutableSha256)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_CONFLICTING_PIN");return;}HoldPin(new(path,new FileInfo(path).Length,expected.ExecutableSha256));
 }
 WorkerPinnedFile NativeExecutable(WorkerPinnedFile sourcePin)
 {
  var source=HoldPin(sourcePin);var path=Path.GetFullPath(sourcePin.Path);if(nativePrograms.TryGetValue(path,out var result))return result;if(sourcePin.Bytes>1048576)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_MANIFEST_BOUND");source.Position=0;var bytes=new byte[checked((int)sourcePin.Bytes)];source.ReadExactly(bytes);using var doc=JsonDocument.Parse(bytes);var native=doc.RootElement.GetProperty("ReplayExecutable");result=new(native.GetProperty("Path").GetString()!,native.GetProperty("Bytes").GetInt64(),native.GetProperty("Sha256").GetString()!);HoldPin(result);nativePrograms.Add(path,result);return result;
 }
 public void Dispose(){lock(gate){if(disposed)return;disposed=true;foreach(var pin in pins.Values)pin.Lease.Dispose();pins.Clear();nativePrograms.Clear();}}
 byte[]? ReadObserved(string path,bool required=false)
 {
  WorkerBridgeFiles.RequireNoLinks(path);if(!File.Exists(path)){if(required||observed.ContainsKey(path))throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_RECEIPT_MISSING");return null;}
  var bytes=WorkerV2Files.Read(path,1048576);WorkerV2Files.RejectDuplicateProperties(bytes);var hash=WorkerV2Files.Hash(bytes);if(observed.TryGetValue(path,out var old)&&old!=hash)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_RECEIPT_CHANGED");observed[path]=hash;return bytes;
 }
 public IReadOnlyList<OwnedProcessIdentity> Read(WorkerV2LaunchPlan plan,ControlAttempt attempt,WorkerPinnedFile selectedAssembly)
 {
  lock(gate)
  {
   ObjectDisposedException.ThrowIf(disposed,this);lastObserved.Clear();var i=plan.Invocation;if(i.RunId!=attempt.RunId||i.Generation!=attempt.Generation||i.StartOperationId!=attempt.StartOperationId||i.SubmittedRequestSha256!=attempt.SubmittedRequestSha256||i.ResolvedCaseSha256!=attempt.ResolvedCaseSha256||i.WorkerAssembly!=selectedAssembly||plan.Assembly!=selectedAssembly)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_INVOCATION_SUBJECT");
   HoldPin(selectedAssembly);
   var result=new List<OwnedProcessIdentity>();using(var current=Process.GetCurrentProcess())result.Add(new(current.Id,current.StartTime.ToUniversalTime().Ticks));
   var bytes=ReadObserved(i.WorkerOwnershipPath,attempt.WorkerIdentity is not null);if(bytes is null)return result;
   var owned=JsonSerializer.Deserialize<WorkerV2Ownership>(bytes,WorkerV2Files.Json)??throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_OWNERSHIP_REQUIRED");
   var invocationBytes=ReadObserved(plan.InvocationPath,true)!;RequireOwnership(owned,i,invocationBytes,attempt,selectedAssembly);
   var cleanup=ReadCleanupPhase(i,owned,attempt);Add(owned.Worker,result,cleanup);
   var executable=NativeExecutable(i.SourceManifest);
   foreach(var (file,lane) in new[]{("market-data-process.json",1u),("market-data-process-xcbf.json",2u)})
   {
    var markerBytes=ReadObserved(Path.Combine(i.MutableDirectory,file));if(markerBytes is null)continue;var child=RequireNativeMarker(markerBytes,owned,executable,lane);Add(child,result,cleanup);
   }
   return result;
  }
 }
 bool ReadCleanupPhase(WorkerV2Invocation invocation,WorkerV2Ownership owned,ControlAttempt attempt)
 {
  var path=Path.Combine(invocation.ProtocolDirectory,"supervision-progress.json");WorkerBridgeFiles.RequireNoLinks(path);if(!File.Exists(path))return false;
  using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);if(input.Length is <2 or >1048576)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PROGRESS_BOUND");var bytes=new byte[checked((int)input.Length)];input.ReadExactly(bytes);var progress=StrictControlJson.Parse(bytes).Deserialize<WorkerSupervisionProgress>(WorkerV2Files.Json)??throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PROGRESS_REQUIRED");
  var selected=attempt with{WorkerIdentity=attempt.WorkerIdentity??new(owned.WorkerToken,owned.Worker.ProcessId,new DateTimeOffset(owned.Worker.ProcessStartedUtcTicks,TimeSpan.Zero),WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(owned,WorkerBridgeFiles.Json)),"CaseWorkerEpochFence.v2")};if(!progressGates.TryGetValue(owned.WorkerToken,out var gate))progressGates.Add(owned.WorkerToken,gate=new());gate.Observe(progress,selected,attempt.OwnerEpoch);return progress.Phase=="Cleanup";
 }
 void Add(WorkerProcessIdentity identity,List<OwnedProcessIdentity> result,bool cleanup)
 {if(identity.ProcessId<=0||identity.ProcessStartedUtcTicks<=0||result.Any(p=>p.Pid==identity.ProcessId))throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_DUPLICATE_PID");var isLive=live(identity);if(!isLive&&!cleanup)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_UNEXPECTED_EXIT");lastObserved.Add(new(identity,isLive?"AuthenticatedLive":"AuthenticatedCleanupExit"));if(isLive)result.Add(new(identity.ProcessId,identity.ProcessStartedUtcTicks,false));}
 public static void RequireOwnership(WorkerV2Ownership owned,WorkerV2Invocation i,byte[] invocationBytes,ControlAttempt attempt,WorkerPinnedFile selectedAssembly)
 {
  var actual=JsonSerializer.Deserialize<WorkerV2Invocation>(invocationBytes,WorkerV2Files.Json);if(actual!=i||owned.Version!=2||owned.RunId!=i.RunId||owned.Generation!=i.Generation||owned.WorkerToken!=i.WorkerToken||owned.SubmittedRequestSha256!=i.SubmittedRequestSha256||owned.ResolvedCaseSha256!=i.ResolvedCaseSha256||owned.LaunchControllerId!=i.ControllerId||owned.LaunchControllerEpoch!=i.ControllerEpoch||owned.InvocationSha256!=WorkerV2Files.Hash(invocationBytes)||owned.WorkerAssemblySha256!=selectedAssembly.Sha256||owned.TargetManifestSha256!=i.TargetManifest.Sha256||owned.GenerationMetadataSha256!=i.GenerationMetadata.Sha256)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_OWNERSHIP_SUBJECT");
  if(attempt.WorkerIdentity is{} selected&&(selected.WorkerToken!=owned.WorkerToken||selected.ProcessId!=owned.Worker.ProcessId||selected.ProcessStartedAtUtc.UtcTicks!=owned.Worker.ProcessStartedUtcTicks||selected.ResourceOwnerSha256!=WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(owned,WorkerBridgeFiles.Json))))throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_SELECTED_WORKER");
 }
 public static WorkerProcessIdentity RequireNativeMarker(byte[] bytes,WorkerV2Ownership owned,WorkerPinnedFile executable,uint lane)
 {
  var n=StrictControlJson.Parse(bytes);JsonObject Obj(string k)=>n[k]?.AsObject()??throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_NATIVE_IDENTITY");var parent=Obj("Controller");var child=Obj("Worker");
  if(n["Version"]?.GetValue<int>()!=1||n["RunId"]?.GetValue<Guid>()!=owned.RunId||n["Generation"]?.GetValue<long>()!=owned.Generation||n["Lane"]?.GetValue<uint>()!=lane||n["WorkerGeneration"]?.GetValue<Guid>() is not{} generation||generation==Guid.Empty||n["ExecutableSha256"]?.GetValue<string>()!=executable.Sha256||parent["ProcessId"]?.GetValue<int>()!=owned.Worker.ProcessId||parent["StartedUtcTicks"]?.GetValue<long>()!=owned.Worker.ProcessStartedUtcTicks||parent["ExecutablePath"]?.GetValue<string>()!=owned.Worker.ExecutablePath||child["ExecutablePath"]?.GetValue<string>()!=executable.Path)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_NATIVE_SUBJECT");
  return new(child["ProcessId"]!.GetValue<int>(),child["StartedUtcTicks"]!.GetValue<long>(),executable.Path,executable.Sha256);
 }
}
// The focused fixture compiles the exact owner above without constructing a Host.
#if !SP09A_PROCESS_FIXTURE
public sealed partial class OwnedResourceHostComposition
{
 readonly AuthenticatedOwnedProcessScope combinedProcessScope=new();
 IReadOnlyList<OwnedProcessIdentity> ReadCombinedProcessScope(TomasAI.IFM.Application.Backtesting.CaseResources.CaseResourcePlan plan,IEnumerable<OwnedProcessIdentity> backendProcesses)
 {
  var current=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current??throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_NO_ATTEMPT");
  var launch=Factory.ResolveAsync(plan.Attempt,CancellationToken.None).GetAwaiter().GetResult();var own=combinedProcessScope.Read(launch,current,worker.Assembly);var all=backendProcesses.Concat(own).ToArray();if(all.GroupBy(p=>p.Pid).Any(g=>g.Select(p=>p.StartedUtcTicks).Distinct().Count()>1))throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_COLLISION");return all.DistinctBy(p=>p.Pid).ToArray();
 }
}

#endif
