using System.Text.Json;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public static class SnapshotControlProbe
{
 public static async Task Run(string packageRoot,EsDailyProfile profile,SnapshotRuntimeProfileBinding binding,EsDailyCanonicalLimits limits)
 {
  if(profile!=EsDailyProfile.SnapshotDecision)throw new InvalidOperationException("Explicit decision-only control component");
  var root=Path.Combine(Path.GetDirectoryName(packageRoot.TrimEnd(Path.DirectorySeparatorChar))!,"control-probe-"+Guid.NewGuid().ToString("N"));if(Directory.Exists(root))throw new IOException("Fresh control fixture required");Directory.CreateDirectory(root);
  var json=EsDailySnapshotJson.CreateOptions();var protocolJson=WorkerV2Files.Json;var controlRoot=Path.Combine(root,"controller");var inventory=LegacyControlInventory.Incomplete("Snapshot control component only; application admission is not qualified");var store=VersionedControlStore.Open(controlRoot,inventory);var lease=store.AcquireOwner(Guid.NewGuid(),0);
  var run=Guid.NewGuid();var operation=Guid.NewGuid();var at=DateTimeOffset.UtcNow;var attempt=new ControlAttempt(run,1,operation,new('a',64),new('b',64),new('c',64),1,1,ControlPhase.Launching,ControlOutcome.None,ControlReconciliation.Pending,ControlWorkerState.Prepared,ControlEvidenceState.Pending,at,at,at.AddSeconds(binding.Resources.TotalSeconds),new());
  var beforeState=store.Read();var state=new CaseControlState(Current:attempt,Effects:[new(Guid.NewGuid(),run,1,lease.Epoch,"Start","Pending",at)]);store.Commit(lease,beforeState.Revision,JsonSerializer.SerializeToNode(state,protocolJson)!.AsObject());
  var mutable=Path.Combine(root,"mutable");foreach(var name in new[]{"inputs","originals","tmp","scratch","protocol"})Directory.CreateDirectory(Path.Combine(mutable,name));var directory=Path.Combine(mutable,"protocol");
  WorkerPinnedFile Existing(string path)=>new(Path.GetFullPath(path),new FileInfo(path).Length,WorkerV2Files.Hash(File.ReadAllBytes(path)));
  WorkerPinnedFile Write(string path,byte[] bytes){File.WriteAllBytes(path,bytes);return Existing(path);}
  var cap=Write(Path.Combine(directory,"capability.bin"),RandomNumberGenerator.GetBytes(32));
  var effect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(File.ReadAllBytes(Path.Combine(packageRoot,"profiles",profile.ToString(),"effect-policy.json")),json)!;
  EsDailyNumber Number(long value,string unit="ns")=>new(EsDailyNumericType.Int64,unit,"SnapshotControlComponent.v1",value.ToString(System.Globalization.CultureInfo.InvariantCulture));
  var clock=new EsDailyClockMapping("Component.Identity.v1","1","Original.UTC","Scenario.UTC","Physical.Monotonic",Number(0),Number(0),Number(1,"ratio"),Number(1,"ratio"));
  var testCase=new EsDailySnapshotCase{CaseId="ControlContractOnly",ContentHash="",Profile=profile,Provenance=new(),FreshState=new("ControlFixture",binding.Manifest.Recipe.RecipeId,"NonExecuting","NoAccount",[],[]),Clock=clock,EffectPolicy=effect,Snapshots=EsDailySnapshotCapture.Capture(new("Component","ControlOnly",Guid.NewGuid()),null,limits),Completion=new(Number(binding.Resources.TotalSeconds*1_000_000_000L),Number(1_000_000_000),Number(5_000_000_000),[],[])};
  var casePin=Write(Path.Combine(mutable,"inputs","case.json"),JsonSerializer.SerializeToUtf8Bytes(testCase,json));var effectPin=Write(Path.Combine(mutable,"inputs","effect.json"),JsonSerializer.SerializeToUtf8Bytes(effect,json));var clockPin=Write(Path.Combine(mutable,"inputs","clock.json"),JsonSerializer.SerializeToUtf8Bytes(clock,json));
  var runtime=new RuntimeBindingRequest(run,1,attempt.SubmittedRequestSha256,new('d',32),root,"127.0.0.1",15432,"nats://127.0.0.1:15433","ComponentPostgresHandle","TransportNotSelected","PaperFutures");var targets=runtime.Validate();
  var runtimePin=Write(Path.Combine(mutable,"inputs","runtime.json"),JsonSerializer.SerializeToUtf8Bytes(new{Request=runtime,CredentialFreeSourceDsn="Host=127.0.0.1;Port=15432;Database="+targets.PostgresDatabase},protocolJson));
  var original=AttemptBudgetIdentity.Create(operation,attempt.SubmittedRequestSha256,at,binding.Resources).BindRun(run,1);var budget=Write(Path.Combine(mutable,"inputs","budget.json"),JsonSerializer.SerializeToUtf8Bytes(original,protocolJson));
  var entry=Existing(Path.Combine(packageRoot,"SnapshotRuntime.QualificationProbe.dll"));var subject=new WorkerControllerFenceSubject(run,1,operation,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,controlRoot,inventory.Sha256,inventory.AdmissionPolicySha256);
  var invocation=new SnapshotWorkerInvocation(1,"CaseSnapshotWorker.v1",subject,lease.ControllerId,lease.Epoch,Guid.NewGuid(),WorkerV2Files.CurrentProcess(),profile,entry,Existing(Path.Combine(packageRoot,"profiles",profile.ToString(),"profile.json")),casePin,effectPin,clockPin,Existing(Path.Combine(packageRoot,"runtime-package-"+profile+".json")),budget,runtimePin,cap,mutable,directory);
  var invocationPin=Write(Path.Combine(mutable,"invocation.json"),JsonSerializer.SerializeToUtf8Bytes(invocation,protocolJson));var checks=new List<string>();
  using(var owner=new SnapshotWorkerControlOwner(invocationPin,limits,componentQualification:true)){
   var before=store.Read().Revision;await owner.RequireAsync(WorkerEpochEffect.Startup,CancellationToken.None);if(store.Read().Revision!=before)throw new Exception("Worker mutated controller store");checks.Add("Actual readonly controller fence admits exact launch without mutating durable state");
   var invoked=false;try{owner.BindSharedConsumer(_=>{invoked=true;throw new Exception();},limits);throw new Exception("Component package published ready");}catch(InvalidOperationException e)when(e.Message=="SNAPSHOT.WORKER.COMPONENT_PACKAGE_CANNOT_DECLARE_READY"){}if(invoked)throw new Exception("Consumer constructed before bootstrap gate");checks.Add("Component closure cannot construct consumer or publish integrated readiness");
   try{using var restart=new SnapshotWorkerControlOwner(invocationPin,limits,true);throw new Exception("Restart resumed strategy");}catch(InvalidDataException e)when(e.Message=="SNAPSHOT.WORKER.RESTART_STRATEGY_REPLAY_FORBIDDEN"){}checks.Add("Retained ownership prevents restart/replay of same attempt");
   var wrong=new WorkerV2Command(2,run,1,lease.ControllerId,lease.Epoch,Guid.NewGuid(),WorkerV2CommandKind.Inspect,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,new('f',64));try{owner.Handle(wrong);throw new Exception("Wrong capability admitted");}catch(InvalidDataException){}checks.Add("Wrong command capability refused");
   lease.Dispose();lease=store.AcquireOwner(Guid.NewGuid(),1);try{await owner.RequireAsync(WorkerEpochEffect.Startup,CancellationToken.None);throw new Exception("Stale epoch admitted");}catch(InvalidDataException){}if(!owner.StopAdmission.IsCancellationRequested)throw new Exception("Stale owner remained admitted");checks.Add("Actual controller takeover cancels old strategy admission");
   var fenced=owner.Handle(new(2,run,1,lease.ControllerId,lease.Epoch,Guid.NewGuid(),WorkerV2CommandKind.AuthenticateAndFence,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,cap.Sha256,WorkerV2Files.CurrentProcess()));if(!fenced.AdmissionClosed||fenced.Code!="SNAPSHOT.NO_RESTART_REPLAY")throw new Exception("Takeover reopened strategy");checks.Add("Authenticated takeover never reopens or replays strategy");
   if(!await owner.JoinAsync())throw new Exception("Control component did not physically join");checks.Add("Physical monitor/tasks joined with truthful snapshot exit record");
  }
  lease.Dispose();var output=new{Scope="SnapshotControlContractComponentsOnly",Checks=checks,Passed=checks.Count,OriginalBudget=original,ControllerFixtureInventoryComplete=false,ApplicationAdmissionQualified=false,ApplicationStarted=false,SourceResourcesProvisioned=false,FinancialLifecycleExecuted=false,OwnershipAndExitRetained=true,Root=root};File.WriteAllBytes(Path.Combine(root,"control-qualification.json"),JsonSerializer.SerializeToUtf8Bytes(output,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(output));
 }
}
