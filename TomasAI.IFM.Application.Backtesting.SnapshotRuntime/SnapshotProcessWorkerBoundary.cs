using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotWorkerLaunchPlan(int Version,WorkerPinnedFile Invocation,WorkerPinnedFile Executable);
public interface ISnapshotWorkerLaunchFactory
{
 Task<SnapshotWorkerLaunchPlan> PrepareAsync(ControlAttemptAddress attempt,JsonObject inputs,CancellationToken token);
 Task<SnapshotWorkerLaunchPlan> ResolveAsync(ControlAttemptAddress attempt,CancellationToken token);
 Task ResetOwnedAsync(ControlAttemptAddress predecessor,CancellationToken token);
}
public sealed record SnapshotFinalizationProof(bool NoFinancialMutation,bool OriginalsPreserved,bool AuditWritersJoined,string EvidenceSha256);
/// <summary>Actual CaseController boundary. Backend-selected immutable apphost only; no relaunch on recovery.</summary>
public sealed class SnapshotProcessWorkerBoundary:ICaseControlWorkerBoundary
{
 readonly VersionedControlStore store;readonly ControlStoreOwnerLease owner;readonly ControllerEffectFence fence;readonly ISnapshotWorkerLaunchFactory factory;readonly EsDailyCanonicalLimits limits;
 readonly Func<ControlAttemptAddress,AttemptSupervisor> budgetFor;readonly Func<SnapshotWorkerLaunchPlan,IReadOnlyDictionary<string,string>> credentials;readonly Func<SnapshotWorkerLaunchPlan,CancellationToken,Task<SnapshotFinalizationProof>> verify;
 readonly SemaphoreSlim launch=new(1,1);readonly Dictionary<Guid,(Process Process,WorkerProcessIdentity? Identity,Task Out,Task Error)> children=[];
 public bool SupportsEpochFenceAndFinalCut=>true;
 public SnapshotProcessWorkerBoundary(VersionedControlStore store,ControlStoreOwnerLease owner,ISnapshotWorkerLaunchFactory factory,EsDailyCanonicalLimits limits,Func<ControlAttemptAddress,AttemptSupervisor> budgetFor,Func<SnapshotWorkerLaunchPlan,IReadOnlyDictionary<string,string>> credentials,Func<SnapshotWorkerLaunchPlan,CancellationToken,Task<SnapshotFinalizationProof>> verify)
 {this.store=store;this.owner=owner;this.factory=factory;this.limits=limits;this.budgetFor=budgetFor;this.credentials=credentials;this.verify=verify;fence=new(store,owner);}
 static string At(SnapshotWorkerInvocation input,string name)=>WorkerV2Files.Within(input.ProtocolDirectory,Path.Combine(input.ProtocolDirectory,name));
 SnapshotWorkerInvocation Validate(ControlAttemptAddress attempt,SnapshotWorkerLaunchPlan plan)
 {
  store.RequireCurrent(owner);WorkerV2Files.Verify(plan.Invocation);WorkerV2Files.Verify(plan.Executable);var input=WorkerV2Files.ReadJson<SnapshotWorkerInvocation>(plan.Invocation.Path,1024*1024);
  if(plan.Version!=1||input.Contract!="CaseSnapshotWorker.v1"||input.Subject.RunId!=attempt.RunId||input.Subject.Generation!=attempt.Generation||input.Subject.SubmittedRequestSha256!=attempt.SubmittedRequestSha256||input.Subject.ResolvedCaseSha256!=attempt.ResolvedCaseSha256||Path.GetFileName(plan.Executable.Path)!="SnapshotWorker.exe")throw new InvalidDataException("SNAPSHOT.BOUNDARY.PLAN_SUBJECT");
  var policy=JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(input.EffectPolicy.Path),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("SNAPSHOT.BOUNDARY.POLICY_NULL");var binding=SnapshotRuntimeProfiles.Resolve(input.ProfileManifest,input.Profile,policy,limits);SnapshotRuntimeProfiles.RequireRuntimeReadiness(binding);
  using var package=new SnapshotConsumedPackage(input.Package,binding.Manifest.ProfileId,"BootstrapReady");if(package.Manifest.EntryAssembly!=input.WorkerAssembly||!package.Manifest.Files.Contains(plan.Executable)||!Path.GetFullPath(plan.Executable.Path).Equals(Path.Combine(Path.GetDirectoryName(input.WorkerAssembly.Path)!,"SnapshotWorker.exe"),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SNAPSHOT.BOUNDARY.EXECUTABLE_NOT_SELECTED");
  WorkerV2Files.Within(input.MutableDirectory,plan.Invocation.Path);WorkerV2Files.Within(input.MutableDirectory,input.ProtocolDirectory);
  var budget=budgetFor(attempt);if(budget.Identity.RunId!=attempt.RunId||budget.Identity.Generation!=attempt.Generation||budget.Identity.SubmittedRequestSha256!=attempt.SubmittedRequestSha256||budget.Profile.Sha256!=binding.Resources.Sha256)throw new InvalidDataException("SNAPSHOT.BOUNDARY.ORIGINAL_BUDGET");return input;
 }
 public async Task PrepareAsync(ControlAttemptAddress attempt,JsonObject inputs,CancellationToken token){fence.Require(attempt,"Prepare");var plan=await factory.PrepareAsync(attempt,(JsonObject)inputs.DeepClone(),token);fence.Require(attempt,"Prepare");_=Validate(attempt,plan);}
 static async Task DrainOutput(StreamReader reader){var buffer=new char[4096];while(await reader.ReadAsync(buffer)>0){} }
 public async Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress attempt,CancellationToken token)
 {
  fence.Require(attempt,"Start");var plan=await factory.ResolveAsync(attempt,token);var input=Validate(attempt,plan);using var hold=new SnapshotConsumedPackage(input.Package,input.Profile+".Runtime.v1","BootstrapReady");if(input.ControllerId!=owner.ControllerId||input.ControllerEpoch!=owner.Epoch)throw new InvalidDataException("SNAPSHOT.BOUNDARY.LAUNCH_OWNER_CHANGED");
  await launch.WaitAsync(token);try{
   fence.Require(attempt,"Start");if(children.ContainsKey(attempt.RunId)||File.Exists(At(input,"snapshot-worker-ownership.json"))||File.Exists(At(input,"snapshot-launch-process.json"))||File.Exists(At(input,"snapshot-permanent-seal.json")))throw new InvalidDataException("SNAPSHOT.BOUNDARY.PREVIOUS_LAUNCH_NO_REPLAY");
   var start=new ProcessStartInfo(plan.Executable.Path){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=input.MutableDirectory};start.ArgumentList.Add(plan.Invocation.Path);start.ArgumentList.Add(plan.Invocation.Sha256);start.Environment.Clear();
   foreach(var name in new[]{"SystemRoot","WINDIR","COMSPEC"})if(Environment.GetEnvironmentVariable(name) is{} value)start.Environment[name]=value;
   var temporary=WorkerV2Files.Within(input.MutableDirectory,Path.Combine(input.MutableDirectory,"tmp"));Directory.CreateDirectory(temporary);start.Environment["TEMP"]=temporary;start.Environment["TMP"]=temporary;start.Environment["PATH"]=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32");start.Environment["DOTNET_ENVIRONMENT"]="Backtesting";start.Environment["ASPNETCORE_ENVIRONMENT"]="Backtesting";
   foreach(var value in credentials(plan)){if(value.Key!="POSTGRES_BACKTEST_KEY")throw new InvalidDataException("SNAPSHOT.BOUNDARY.UNDECLARED_CREDENTIAL_ENVIRONMENT");start.Environment[value.Key]=value.Value;}if(!start.Environment.ContainsKey("POSTGRES_BACKTEST_KEY"))throw new InvalidDataException("SNAPSHOT.BOUNDARY.SOURCE_CREDENTIAL_REQUIRED");
   fence.Require(attempt,"Start");var process=Process.Start(start)??throw new IOException("Snapshot worker creation failed");children.Add(attempt.RunId,(process,null,DrainOutput(process.StandardOutput),DrainOutput(process.StandardError)));
   var actual=await SnapshotProcessExitEvidence.AuthenticateStartedAsync(process,plan.Executable.Path,plan.Executable.Sha256,TimeSpan.FromSeconds(Math.Min(120,budgetFor(attempt).Profile.IoSeconds)),()=>fence.Require(attempt,"Start"),token);if(actual.ExecutableSha256!=plan.Executable.Sha256)throw new InvalidDataException("SNAPSHOT.BOUNDARY.STARTED_IMAGE_CHANGED");var retained=children[attempt.RunId];children[attempt.RunId]=(retained.Process,actual,retained.Out,retained.Error);WorkerV2Files.WriteImmutable(At(input,"snapshot-launch-process.json"),actual);
  }finally{launch.Release();}
  await WaitFile(attempt,input,At(input,"snapshot-startup-ready.json"),"Start",token);var reply=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(At(input,"snapshot-startup-ready.json"));var ownership=Ownership(input,plan);
  if(reply.Contract!="CaseSnapshotWorker.v1"||reply.Status!="SnapshotReady"||!reply.SnapshotConsumerBound||reply.FinancialPermission||reply.RunId!=attempt.RunId||reply.Generation!=attempt.Generation)throw new InvalidDataException("SNAPSHOT.BOUNDARY.READINESS_SCOPE");
  var startTask=StartAfterRunning(attempt,input);budgetFor(attempt).TrackExpectedWait(startTask);return Identity(input,ownership);
 }
 async Task StartAfterRunning(ControlAttemptAddress attempt,SnapshotWorkerInvocation input)
 {
  try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(budgetFor(attempt).Profile.IoSeconds));while(true){store.RequireCurrent(owner);var current=store.Read().State.Deserialize<CaseControlState>(WorkerV2Files.Json)?.Current;if(current is null||current.RunId!=attempt.RunId||current.Generation!=attempt.Generation||current.UserStopRequested||File.Exists(At(input,"snapshot-permanent-seal.json"))||current.Phase is ControlPhase.Finalizing or ControlPhase.Terminal)return;if(current.Phase==ControlPhase.Running){if(current.AdmissionClosed||current.OwnerEpoch!=owner.Epoch||current.SubmittedRequestSha256!=attempt.SubmittedRequestSha256||current.ResolvedCaseSha256!=attempt.ResolvedCaseSha256)return;var id=WorkerV2OperationIds.Replay(input.Subject.StartOperationId);Post(input,new(2,attempt.RunId,attempt.Generation,owner.ControllerId,owner.Epoch,id,WorkerV2CommandKind.Replay,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,input.Capability.Sha256));return;}await Task.Delay(10,timeout.Token);}}
  catch{try{WorkerV2Files.WriteImmutable(At(input,"snapshot-start-dispatch-unproven.json"),new{Version=1,attempt.RunId,attempt.Generation,Code="SNAPSHOT.INITIAL_START_UNPROVEN_NO_REPLAY"});}catch{}}
 }
 static void Post(SnapshotWorkerInvocation input,WorkerV2Command command){Directory.CreateDirectory(At(input,"commands"));WorkerV2Files.WriteImmutable(At(input,"commands/"+command.OperationId.ToString("N")+".json"),command);}
 async Task WaitFile(ControlAttemptAddress attempt,SnapshotWorkerInvocation input,string path,string kind,CancellationToken token)
 {
  var budget=budgetFor(attempt);var remaining=budget.Identity.HardDeadlineUtc-DateTimeOffset.UtcNow;if(remaining<=TimeSpan.Zero)throw new TimeoutException("Original attempt deadline expired");using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token,budget.CleanupToken);deadline.CancelAfter(TimeSpan.FromSeconds(Math.Min(budget.Profile.IoSeconds,remaining.TotalSeconds)));
  while(!File.Exists(path)){fence.Require(attempt,kind);await Task.Delay(10,deadline.Token);}fence.Require(attempt,kind);
 }
 static SnapshotWorkerOwnership Ownership(SnapshotWorkerInvocation input,SnapshotWorkerLaunchPlan plan){var value=WorkerV2Files.ReadJson<SnapshotWorkerOwnership>(At(input,"snapshot-worker-ownership.json"));if(value.Contract!="CaseSnapshotWorker.v1"||value.RunId!=input.Subject.RunId||value.Generation!=input.Subject.Generation||value.WorkerToken!=input.WorkerToken||value.InvocationSha256!=plan.Invocation.Sha256||value.WorkerAssemblySha256!=input.WorkerAssembly.Sha256||value.ProfileSha256!=input.ProfileManifest.Sha256||value.PackageSha256!=input.Package.Sha256)throw new InvalidDataException("SNAPSHOT.BOUNDARY.OWNERSHIP_SUBJECT");return value;}
 static ControlledWorkerIdentity Identity(SnapshotWorkerInvocation input,SnapshotWorkerOwnership value)=>SnapshotWorkerControlIdentity.Create(value);
 static ControlBusinessCut? Cut(SnapshotWorkerControlReply reply)=>reply.Cut is{} c?new(c.BusinessUtc,c.LastSourceOrdinal,c.FrameSequence,"SnapshotNoNative"):null;
 public async Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token)
 {
  fence.Require(attempt,"CloseAdmission");var plan=await factory.ResolveAsync(attempt,token);var input=Validate(attempt,plan);var seal=At(input,"snapshot-permanent-seal.json");if(!File.Exists(seal))WorkerV2Files.WriteImmutable(seal,new WorkerV2Seal(2,attempt.RunId,attempt.Generation,owner.ControllerId,owner.Epoch,Guid.NewGuid(),reason.ToString(),null,false,true,DateTimeOffset.UtcNow));
  await launch.WaitAsync(token);try{fence.Require(attempt,"CloseAdmission");}finally{launch.Release();}
  if(!File.Exists(At(input,"snapshot-worker-ownership.json")))throw new InvalidDataException("SNAPSHOT.BOUNDARY.STARTED_PROCESS_NOT_PROVEN_ABSENT_OR_OWNED");
  var actual=Ownership(input,plan);var identity=Identity(input,actual);if(worker is not null&&worker!=identity)throw new InvalidDataException("SNAPSHOT.BOUNDARY.RECORDED_WORKER_CHANGED");
  var exit=At(input,"snapshot-worker-exit.json");SnapshotWorkerControlReply reply;
  if(File.Exists(exit))reply=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(exit);else{var command=Guid.NewGuid();Post(input,new(2,attempt.RunId,attempt.Generation,owner.ControllerId,owner.Epoch,command,WorkerV2CommandKind.Seal,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,input.Capability.Sha256));await WaitFile(attempt,input,At(input,"replies/"+command.ToString("N")+".json"),"CloseAdmission",token);reply=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(At(input,"replies/"+command.ToString("N")+".json"));}
  RequireReply(attempt,input,reply);return new(true,reply.AdmissionClosed,identity,Cut(reply),[],WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(reply,WorkerV2Files.Json)),reply.BusinessAdmissionEstablished);
 }
 public async Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress attempt,WorkerCloseReceipt closed,CancellationToken token)
 {
  fence.Require(attempt,"DrainAndJoin");var plan=await factory.ResolveAsync(attempt,token);var input=Validate(attempt,plan);if(!File.Exists(At(input,"snapshot-permanent-seal.json")))throw new InvalidDataException("SNAPSHOT.BOUNDARY.DRAIN_REQUIRES_SEAL");var owned=Ownership(input,plan);if(closed.Worker!=Identity(input,owned))throw new InvalidDataException("SNAPSHOT.BOUNDARY.DRAIN_WORKER_CHANGED");
  var exit=At(input,"snapshot-worker-exit.json");if(!File.Exists(exit)){var id=Guid.NewGuid();Post(input,new(2,attempt.RunId,attempt.Generation,owner.ControllerId,owner.Epoch,id,WorkerV2CommandKind.Shutdown,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,input.Capability.Sha256));await WaitFile(attempt,input,exit,"DrainAndJoin",token);}
  var reply=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(exit);RequireReply(attempt,input,reply);
  var budget=budgetFor(attempt);var deadline=DateTimeOffset.UtcNow.AddSeconds(budget.Profile.JoinSeconds);while(WorkerV2Files.IsAlive(owned.Worker)){fence.Require(attempt,"DrainAndJoin");if(DateTimeOffset.UtcNow>=deadline)throw new TimeoutException("Owned worker physical join budget exceeded");await Task.Delay(10,token);}
  if(children.TryGetValue(attempt.RunId,out var child)){
   await Task.WhenAll(child.Out,child.Error).WaitAsync(TimeSpan.FromSeconds(budget.Profile.JoinSeconds),token);fence.Require(attempt,"DrainAndJoin");
   if(child.Identity is not{} authenticated||authenticated!=owned.Worker)throw new InvalidDataException("SNAPSHOT.BOUNDARY.EXIT_OS_HANDLE_SUBJECT_MISMATCH");
   var observed=SnapshotProcessExitEvidence.Observe(child.Process,authenticated,input,plan.Invocation.Sha256,owner.ControllerId,owner.Epoch);fence.Require(attempt,"DrainAndJoin");SnapshotProcessExitEvidence.Persist(input,observed);
   child.Process.Dispose();children.Remove(attempt.RunId);
  }
  var actualExit=SnapshotProcessExitEvidence.Read(input,owned.Worker,plan.Invocation.Sha256);var executionSucceeded=SnapshotProcessExitEvidence.Successful(actualExit);
  var proof=await verify(plan,token);fence.Require(attempt,"DrainAndJoin");if(proof.EvidenceSha256.Length!=64||!proof.EvidenceSha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("SNAPSHOT.BOUNDARY.FINALIZATION_EVIDENCE_HASH");var complete=executionSucceeded&&reply.SnapshotWorkflowJoined&&proof.NoFinancialMutation&&proof.OriginalsPreserved&&proof.AuditWritersJoined;
  var combined=WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(new{FinalizationProofSha256=proof.EvidenceSha256,PhysicalJoined=true,ExecutionSucceeded=executionSucceeded,ActualExit=actualExit,ExitReceiptUnavailable=actualExit is null},WorkerV2Files.Json));
  return new(true,Cut(reply),complete?ControlReconciliation.NotRequired:ControlReconciliation.Incomplete,proof.OriginalsPreserved,false,[],combined);
 }
 public async Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? recorded,CancellationToken token)
 {
  fence.Require(attempt,"AuthenticateExisting");var plan=await factory.ResolveAsync(attempt,token);var input=Validate(attempt,plan);var actual=Ownership(input,plan);var identity=Identity(input,actual);if(recorded is not null&&recorded!=identity)throw new InvalidDataException("SNAPSHOT.BOUNDARY.RECOVERY_SUBJECT_CHANGED");
  if(!WorkerV2Files.IsAlive(actual.Worker)){var exit=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(At(input,"snapshot-worker-exit.json"));RequireReply(attempt,input,exit,allowOriginalEpoch:true);if(!exit.AdmissionClosed||!exit.SnapshotWorkflowJoined)throw new InvalidDataException("SNAPSHOT.BOUNDARY.EXITED_WORK_UNJOINED");return new(true,true,identity,WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(exit,WorkerV2Files.Json)));}
  if(!WorkerV2Files.AuthenticateProcess(actual.Worker))throw new InvalidDataException("SNAPSHOT.BOUNDARY.LIVE_WORKER_IDENTITY");var id=Guid.NewGuid();Post(input,new(2,attempt.RunId,attempt.Generation,owner.ControllerId,owner.Epoch,id,WorkerV2CommandKind.AuthenticateAndFence,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,input.Capability.Sha256,WorkerV2Files.CurrentProcess()));var path=At(input,"replies/"+id.ToString("N")+".json");await WaitFile(attempt,input,path,"AuthenticateExisting",token);var reply=WorkerV2Files.ReadJson<SnapshotWorkerControlReply>(path);RequireReply(attempt,input,reply);if(!reply.AdmissionClosed||reply.Code!="SNAPSHOT.NO_RESTART_REPLAY")throw new InvalidDataException("SNAPSHOT.BOUNDARY.RECOVERY_NOT_FENCED");return new(true,true,identity,WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(reply,WorkerV2Files.Json)));
 }
 void RequireReply(ControlAttemptAddress attempt,SnapshotWorkerInvocation input,SnapshotWorkerControlReply reply,bool allowOriginalEpoch=false){if(reply.Version!=1||reply.Contract!="CaseSnapshotWorker.v1"||reply.RunId!=attempt.RunId||reply.Generation!=attempt.Generation||reply.WorkerToken!=input.WorkerToken||reply.ProfileSha256!=input.ProfileManifest.Sha256||reply.PackageSha256!=input.Package.Sha256||reply.FinancialPermission||!allowOriginalEpoch&&reply.ControllerEpoch!=owner.Epoch)throw new InvalidDataException("SNAPSHOT.BOUNDARY.REPLY_SCOPE_OR_EPOCH");}
 public async Task ResetFreshAsync(ControlAttemptAddress attempt,CancellationToken token){fence.Require(attempt,"ResetFresh");await factory.ResetOwnedAsync(attempt,token);fence.Require(attempt,"ResetFresh");}
}
