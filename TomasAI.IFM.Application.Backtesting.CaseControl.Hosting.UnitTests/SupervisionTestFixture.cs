using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
internal sealed class SupervisionTestFixture:IDisposable
{
 public const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 public static byte[] Profile(int noProgress=2,int phase=20,int total=60,int cleanup=5,int join=5)
 {
  object S(int n)=>new{value=n,unit="Seconds"};
  return JsonSerializer.SerializeToUtf8Bytes(new{schemaVersion=1,profileId="controller-component-only",totalAttemptPhysicalSeconds=total,cleanupReservePhysicalSeconds=cleanup+join,fixturePreparationBudget=S(1),limits=new{phaseTimeout=S(phase),ioTimeout=S(5),noProgressTimeout=S(noProgress),cleanupTimeout=S(cleanup),joinTimeout=S(join),queueItems=1024,queueBytes=1048576,inFlight=64,processMemoryBytes=4294967296L,databasePoolConnections=64,diskBytes=10737418240L,originalRetentionBytes=5368709120L,temporaryBytes=4294967296L,freeSpaceReserveBytes=1,pageItems=1000,responseBytes=2097152,consoleLines=4096,startupCausalReceiptLimit=10000,defaultCausalReceiptLimit=10000},chart=new{inFlight=1,databaseConnections=2,pagePoints=2048,pollPhysicalMilliseconds=1000,maximumCharts=16,maximumSeries=64,pointsPerSeries=16384,totalPoints=65536,plotBytes=2097152,metadataBytes=262144}});
 }
 public sealed class Clock:TimeProvider
 {DateTimeOffset utc=DateTimeOffset.UtcNow;long ticks;public override DateTimeOffset GetUtcNow()=>utc;public override long GetTimestamp()=>ticks;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;public void Advance(double seconds){utc=utc.AddSeconds(seconds);ticks+=TimeSpan.FromSeconds(seconds).Ticks;}public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)=>new Timer();sealed class Timer:ITimer{public bool Change(TimeSpan dueTime,TimeSpan period)=>true;public void Dispose(){}public ValueTask DisposeAsync()=>ValueTask.CompletedTask;}}
 public sealed class Validation:ICaseControlPreflight
 {public int Calls;public Action? Entered;public TaskCompletionSource? Block;public async Task<QualifiedControlCase> VerifyAsync(JsonObject input,CancellationToken token){Calls++;Entered?.Invoke();if(Block is not null)await Block.Task;return new(H,H,DateTimeOffset.Parse("2026-11-04T14:25:00Z"),DateTimeOffset.Parse("2026-11-04T14:38:00Z"));}}

 public sealed class Boundary:ICaseControlWorkerBoundary
 {
  public bool SupportsEpochFenceAndFinalCut=>true;public int Prepares,Starts,Closes,Drains,Resets;public TaskCompletionSource? BlockDrain,BlockReset;public TaskCompletionSource ResetEntered=new(TaskCreationOptions.RunContinuationsAsynchronously);public ControlledWorkerIdentity Identity=new(Guid.NewGuid(),1234,DateTimeOffset.Parse("2026-11-04T14:25:00Z"),H,"CaseWorkerEpochFence.v2");
  public Task PrepareAsync(ControlAttemptAddress a,JsonObject input,CancellationToken t){Prepares++;return Task.CompletedTask;}
  public Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress a,CancellationToken t){Starts++;return Task.FromResult(Identity);}
  public Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress a,ControlledWorkerIdentity? w,ControlCloseReason reason,CancellationToken t){Closes++;return Task.FromResult(new WorkerCloseReceipt(true,true,w,w is null?null:new(DateTimeOffset.Parse("2026-11-04T14:34:00Z"),5,5,"5"),[],H,w is not null));}
  public async Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress a,WorkerCloseReceipt c,CancellationToken t){Drains++;if(BlockDrain is not null)await BlockDrain.Task;return new(true,c.FinalCut,ControlReconciliation.NotRequired,true,false,[],H);}
  public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress a,ControlledWorkerIdentity? w,CancellationToken t)=>Task.FromResult(new WorkerRecoveryReceipt(true,true,w,H));
  public async Task ResetFreshAsync(ControlAttemptAddress a,CancellationToken t){Resets++;ResetEntered.TrySetResult();if(BlockReset is not null)await BlockReset.Task;}
 }
 public sealed class Progress:IAuthenticatedWorkerProgressSource{public WorkerSupervisionProgress? Value;public Task<WorkerSupervisionProgress?> ReadAsync(ControlAttempt a,CancellationToken token)=>Task.FromResult(Value);}
 public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-control-supervision-"+Guid.NewGuid().ToString("N"));public readonly Clock Time=new();public readonly VersionedControlStore Store;public ControlStoreOwnerLease Lease;public PersistedControlSupervision Supervision;public readonly Validation Preflight=new();public readonly Boundary Worker=new();public readonly CaseController Controller;public readonly Progress Source=new();public ControlResourceSelection Selection;
 public SupervisionTestFixture(byte[]? profile=null)
 {
  var path=Root+".profile.json";File.WriteAllBytes(path,profile??Profile());Selection=new(H,new(path,WorkerBridgeFiles.Hash(File.ReadAllBytes(path))));var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="Controller supervision fixtures only; no business",coverage="Complete",exportRevision="Fixture",sourceSchemaSha256=H,sourceSnapshotSha256=H,writerAdmissionClosed=true,operations=Array.Empty<object>()}));Store=VersionedControlStore.Open(Root,inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);Supervision=new(Root,[Selection],()=>Store.RequireCurrent(Lease),Time);Controller=new(Store,Lease,Preflight,Worker,new ControlCapabilityAuthorization(H,[ControlPermission.Read,ControlPermission.Start,ControlPermission.Stop,ControlPermission.Reset,ControlPermission.Report]),physicalClock:Time,supervision:Supervision);
 }
 public StartControlRequest Request(Guid? op=null)=>new(op??Guid.NewGuid(),0,new(){["schemaVersion"]=2,["caseSha256"]=H});
 public Task<CaseControlState> Status()=>Controller.ReadStatusAsync(H);
 public async Task<ControlAttempt> Accept(){await Controller.StartAsync(Request(),H);return(await Status()).Current!;}
 public async Task<ControlAttempt> Run(){var a=await Accept();await Controller.AdvanceAsync(a.RunId,a.Generation,a.Revision,H);return(await Status()).Current!;}
 public ControlSupervisionMonitor Monitor()=>new(Store,Lease,Controller,Supervision,Source,H);
 public void Dispose(){Preflight.Block?.TrySetResult();Worker.BlockDrain?.TrySetResult();Worker.BlockReset?.TrySetResult();Supervision.Dispose();Lease.Dispose();File.Delete(Selection.ResourceProfile.Path);if(Directory.Exists(Root))Directory.Delete(Root,true);}
}
