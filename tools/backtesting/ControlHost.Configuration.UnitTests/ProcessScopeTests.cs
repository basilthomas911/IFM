using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class ProcessScopeTests
{
 static ProcessScopeTests()
 {
  var owner=typeof(AuthenticatedOwnedProcessScope).Assembly;var bytes=File.ReadAllBytes(owner.Location);var actual=WorkerV2Files.Hash(bytes);var expected=Environment.GetEnvironmentVariable("IFM_W10_PROCESS_SCOPE_HOST_SHA")??throw new InvalidDataException("Expected process-scope Host owner pin required before effects");Assert.Equal(expected,actual);
  var pinFile=Environment.GetEnvironmentVariable("IFM_W10_PROCESS_SCOPE_DEPENDENCY_PINS")??throw new InvalidDataException("Expected process-scope dependency pins required before effects");
  var dependencyPins=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(pinFile))??throw new InvalidDataException("Invalid process-scope dependency pins");
  #if SP09A_PROCESS_FIXTURE
  var required=new[]{"TomasAI.IFM.Application.Backtesting.CaseSupervision","TomasAI.IFM.Application.Backtesting.CaseControl","TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge","TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2"};
#else
  var required=new[]{"NATS.Client.Core","NATS.Client.JetStream","TomasAI.IFM.Application.Api.Server.Core","TomasAI.IFM.Framework.Messaging.Nats","TomasAI.IFM.Framework.Storage","TomasAI.IFM.Application.Storage"};
#endif
  Assert.Equal(required.Length,dependencyPins.Count);var verified=new Dictionary<string,string>();
  foreach(var name in required){Assert.True(dependencyPins.TryGetValue(name,out var pin));var assembly=System.Reflection.Assembly.Load(new System.Reflection.AssemblyName(name));Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,name+".dll")),Path.GetFullPath(assembly.Location));var hash=WorkerV2Files.Hash(File.ReadAllBytes(assembly.Location));Assert.Equal(pin,hash);verified.Add(name,hash);}
  var receipt=Environment.GetEnvironmentVariable("IFM_W10_PROCESS_SCOPE_PROOF")??throw new InvalidDataException("Process-scope owner proof path required");using var output=new FileStream(receipt,FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(output,new{Scope="AggregateProcessScopeComponentOwnerAndDependenciesBeforeFixtureEffects",OwnerPath=owner.Location,Sha256=actual,VerifiedDependencies=verified,ApplicationStarted=false,FullLifecycleExecuted=false});output.Flush(true);
 }
 const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 sealed class Fixture:IDisposable
 {
  public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-memory-scope-"+Guid.NewGuid().ToString("N"));public WorkerV2LaunchPlan Plan;public ControlAttempt Attempt;public WorkerV2Ownership Owned;public WorkerPinnedFile Exe;
  WorkerPinnedFile Pin(string file,byte[] bytes){var p=Path.Combine(Root,file);File.WriteAllBytes(p,bytes);return new(p,bytes.LongLength,WorkerV2Files.Hash(bytes));}
  public Fixture(){Directory.CreateDirectory(Root);var run=Guid.NewGuid();var start=Guid.NewGuid();var at=DateTimeOffset.UtcNow;var assembly=Pin("worker.dll",[1]);Exe=Pin("native.exe",[2]);var source=Pin("source.json",JsonSerializer.SerializeToUtf8Bytes(new{ReplayExecutable=Exe}));var other=Pin("other.json",[3]);var controller=new WorkerProcessIdentity(99001,1,"controller.exe",H);var i=new WorkerV2Invocation(2,run,1,Guid.NewGuid(),1,Guid.NewGuid(),start,H,H,Root,H,H,controller,other,assembly,source,other,other,other,Root,Root,Path.Combine(Root,"cap"),Path.Combine(Root,"ownership.json"));var invocation=Pin("invocation.json",JsonSerializer.SerializeToUtf8Bytes(i,WorkerV2Files.Json));Plan=new(2,i,invocation.Path,other,assembly,other);Attempt=new(run,1,start,H,H,H,1,1,ControlPhase.Launching,ControlOutcome.None,ControlReconciliation.Pending,ControlWorkerState.Prepared,ControlEvidenceState.Pending,at,at,at.AddMinutes(1),new());Owned=new(2,run,1,i.WorkerToken,H,H,new(99002,2,"worker.exe",H),assembly.Sha256,invocation.Sha256,other.Sha256,other.Sha256,i.ControllerId,1);}
  public void UseReal(WorkerProcessIdentity worker,WorkerPinnedFile exe){Exe=exe;var source=Pin("source.json",JsonSerializer.SerializeToUtf8Bytes(new{ReplayExecutable=exe}));var i=Plan.Invocation with{SourceManifest=source};var invocation=Pin("invocation.json",JsonSerializer.SerializeToUtf8Bytes(i,WorkerV2Files.Json));Plan=Plan with{Invocation=i};Owned=Owned with{Worker=worker,InvocationSha256=invocation.Sha256};}
  public void WriteOwner()=>File.WriteAllBytes(Plan.Invocation.WorkerOwnershipPath,JsonSerializer.SerializeToUtf8Bytes(Owned,WorkerV2Files.Json));
  public byte[] Marker(int nativePid=99003,long nativeStart=3)=>JsonSerializer.SerializeToUtf8Bytes(new{Version=1,RunId=Owned.RunId,Generation=Owned.Generation,WorkerGeneration=Guid.NewGuid(),Lane=1,ExecutableSha256=Exe.Sha256,Controller=new{ProcessId=Owned.Worker.ProcessId,StartedUtcTicks=Owned.Worker.ProcessStartedUtcTicks,Owned.Worker.ExecutablePath},Worker=new{ProcessId=nativePid,StartedUtcTicks=nativeStart,ExecutablePath=Exe.Path}});
  readonly List<AuthenticatedOwnedProcessScope> scopes=[];public AuthenticatedOwnedProcessScope Scope(Func<WorkerProcessIdentity,bool>? observer=null){var result=observer is null?new AuthenticatedOwnedProcessScope():new AuthenticatedOwnedProcessScope(observer);scopes.Add(result);return result;}
  public void Dispose(){foreach(var scope in scopes)scope.Dispose();Directory.Delete(Root,true);}
 }
 [Fact]public void Startup_before_ready_includes_authenticated_worker_native_and_controller()
 {using var f=new Fixture();f.WriteOwner();File.WriteAllBytes(Path.Combine(f.Root,"market-data-process.json"),f.Marker());var scope=f.Scope(_=>true).Read(f.Plan,f.Attempt,f.Plan.Assembly);Assert.Equal(3,scope.Count);Assert.Contains(scope,p=>p.Pid==99002);Assert.Contains(scope,p=>p.Pid==99003);Assert.Contains(scope,p=>p.Pid==Environment.ProcessId);}
 [Fact]public void Prelaunch_missing_owner_does_not_adopt_pid(){using var f=new Fixture();Assert.Single(f.Scope(_=>throw new Exception()).Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Theory][InlineData("WorkerToken")][InlineData("LaunchControllerId")][InlineData("WorkerAssemblySha256")][InlineData("InvocationSha256")][InlineData("RunId")]
 public void Forged_ownership_rejected(string key){using var f=new Fixture();var n=JsonSerializer.SerializeToNode(f.Owned,WorkerV2Files.Json)!;n[key]=key.Contains("Sha256")?JsonValue.Create(new string('b',64)):JsonValue.Create(Guid.NewGuid());File.WriteAllText(f.Plan.Invocation.WorkerOwnershipPath,n.ToJsonString());Assert.Throws<SupervisionException>(()=>f.Scope(_=>true).Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Theory][InlineData("parent")][InlineData("program")][InlineData("lane")]
 public void Native_marker_requires_exact_parent_program_lane(string mutation){using var f=new Fixture();f.WriteOwner();var n=JsonNode.Parse(f.Marker())!;if(mutation=="parent")n["Controller"]!["StartedUtcTicks"]=99;else if(mutation=="program")n["ExecutableSha256"]=new string('b',64);else n["Lane"]=2;File.WriteAllText(Path.Combine(f.Root,"market-data-process.json"),n.ToJsonString());Assert.Throws<SupervisionException>(()=>f.Scope(_=>true).Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Fact]public void Missing_or_changed_observed_receipt_fails_closed(){using var f=new Fixture();f.WriteOwner();var resolver=f.Scope(_=>true);resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly);File.Delete(f.Plan.Invocation.WorkerOwnershipPath);Assert.Throws<SupervisionException>(()=>resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly));f.WriteOwner();File.AppendAllText(f.Plan.Invocation.WorkerOwnershipPath," ");Assert.Throws<SupervisionException>(()=>resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Fact]public void Reused_pid_is_never_counted_as_owned(){using var f=new Fixture();f.WriteOwner();Assert.Throws<SupervisionException>(()=>f.Scope(_=>throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PID_REUSED_OR_CHANGED")).Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Fact]public void Actual_authenticated_helper_processes_are_in_one_sampled_memory_total()
 {
  using var f=new Fixture();var cmd=Path.Combine(Environment.SystemDirectory,"cmd.exe");System.Diagnostics.Process Start(){var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cmd){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true})!;return p;}
  using var worker=Start();using var native=Start();try
  {
   var w=WorkerV2Files.Inspect(worker);var n=WorkerV2Files.Inspect(native);var exe=new WorkerPinnedFile(cmd,new FileInfo(cmd).Length,n.ExecutableSha256);f.UseReal(w,exe);f.WriteOwner();File.WriteAllBytes(Path.Combine(f.Root,"market-data-process.json"),f.Marker(n.ProcessId,n.ProcessStartedUtcTicks));var scope=f.Scope().Read(f.Plan,f.Attempt,f.Plan.Assembly);Assert.Equal(3,scope.Count);
   var profile=new SupervisionProfile(H,"aggregate",60,10,10,30,5,30,5,2,10,10000,4,long.MaxValue,2,10000000,10000000,1000000,1,10,10000,10,new(1,1,10,1000,1,1,10,10,1000,1000),10000,10000);using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),H,DateTimeOffset.UtcNow,profile,TimeProvider.System),_=>{});var sample=new ResourceWatchdog(owner).SampleResources(scope,[new(f.Root,ResourceDiskKind.Mutable)]);Assert.True(sample.PrivateMemoryBytes>0);using var current=System.Diagnostics.Process.GetCurrentProcess();Assert.True(sample.PrivateMemoryBytes>=current.PrivateMemorySize64/2);Assert.Equal(3,scope.Select(p=>p.Pid).Distinct().Count());
   using var capped=new AttemptSupervisor(profile with{ProcessMemoryBytes=1},AttemptBudgetIdentity.Create(Guid.NewGuid(),H,DateTimeOffset.UtcNow,profile,TimeProvider.System),_=>{});Assert.Throws<SupervisionException>(()=>new ResourceWatchdog(capped).SampleResources(scope,[new(f.Root,ResourceDiskKind.Mutable)]));
  }
  finally{foreach(var p in new[]{worker,native}){if(!p.HasExited)p.Kill();Assert.True(p.WaitForExit(5000));}}
 }

 [Fact]public void Native_exit_requires_authenticated_cleanup_phase_before_it_is_allowed()
 {using var f=new Fixture();f.WriteOwner();File.WriteAllBytes(Path.Combine(f.Root,"market-data-process.json"),f.Marker());var resolver=f.Scope(p=>p.ProcessId!=99003);Assert.Throws<SupervisionException>(()=>resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly));var progress=new WorkerSupervisionProgress(1,f.Owned.RunId,1,f.Owned.WorkerToken,1,1,"Cleanup",null);File.WriteAllBytes(Path.Combine(f.Root,"supervision-progress.json"),JsonSerializer.SerializeToUtf8Bytes(progress,WorkerV2Files.Json));Assert.Equal(2,resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly).Count);Assert.Contains(resolver.Snapshot(),p=>p.Identity.ProcessId==99003&&p.State=="AuthenticatedCleanupExit");}
 [Theory][InlineData("WorkerToken")][InlineData("ControllerEpoch")]
 public void Forged_cleanup_receipt_cannot_authorize_exited_native(string key)
 {using var f=new Fixture();f.WriteOwner();File.WriteAllBytes(Path.Combine(f.Root,"market-data-process.json"),f.Marker());var p=JsonSerializer.SerializeToNode(new WorkerSupervisionProgress(1,f.Owned.RunId,1,f.Owned.WorkerToken,1,1,"Cleanup",null),WorkerV2Files.Json)!;p[key]=key=="WorkerToken"?JsonValue.Create(Guid.NewGuid()):JsonValue.Create(2);File.WriteAllText(Path.Combine(f.Root,"supervision-progress.json"),p.ToJsonString());Assert.Throws<SupervisionException>(()=>f.Scope(i=>i.ProcessId!=99003).Read(f.Plan,f.Attempt,f.Plan.Assembly));}

 [Fact]public void Previously_admitted_native_marker_cannot_disappear_even_with_cleanup_proof()
 {using var f=new Fixture();f.WriteOwner();var path=Path.Combine(f.Root,"market-data-process.json");File.WriteAllBytes(path,f.Marker());var resolver=f.Scope(_=>true);resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly);File.Delete(path);Assert.Throws<SupervisionException>(()=>resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Fact]public void Controller_selected_worker_pid_and_resource_owner_hash_must_match()
 {using var f=new Fixture();f.WriteOwner();var selected=f.Attempt with{WorkerIdentity=new(f.Owned.WorkerToken,99099,new DateTimeOffset(f.Owned.Worker.ProcessStartedUtcTicks,TimeSpan.Zero),H,"CaseWorkerEpochFence.v2")};Assert.Throws<SupervisionException>(()=>f.Scope(_=>true).Read(f.Plan,selected,f.Plan.Assembly));}

 [Fact]public void Repeated_sampling_verifies_binary_pins_once_and_holds_read_only_handles_until_disposed()
 {using var f=new Fixture();f.WriteOwner();var resolver=f.Scope(_=>true);resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly);var initial=resolver.CapturePinCache();Assert.Equal(3,initial.Files);for(var i=0;i<20;i++)resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly);Assert.Equal(initial,resolver.CapturePinCache());foreach(var path in new[]{f.Plan.Assembly.Path,f.Plan.Invocation.SourceManifest.Path,f.Exe.Path})Assert.Throws<IOException>(()=>{using var write=new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite);});resolver.Dispose();Assert.True(resolver.CapturePinCache().Disposed);Assert.Equal(0,resolver.CapturePinCache().Files);using(var write=new FileStream(f.Plan.Assembly.Path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}Assert.Throws<ObjectDisposedException>(()=>resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly));}
 [Fact]public void Conflicting_same_path_pin_is_rejected_before_using_cached_bytes()
 {using var f=new Fixture();f.WriteOwner();var resolver=f.Scope(_=>true);resolver.Read(f.Plan,f.Attempt,f.Plan.Assembly);var conflicting=f.Plan.Assembly with{Sha256=new string('b',64)};var changed=f.Plan with{Assembly=conflicting,Invocation=f.Plan.Invocation with{WorkerAssembly=conflicting}};var error=Assert.Throws<SupervisionException>(()=>resolver.Read(changed,f.Attempt,conflicting));Assert.Equal("SUPERVISION.PROCESS_SCOPE_CONFLICTING_PIN",error.Code);Assert.Equal(3,resolver.CapturePinCache().Files);}

}
