using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public sealed class AtomicEffectFenceTests
{
 sealed class Fixture:IDisposable
 {
  public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-atomic-fence-"+Guid.NewGuid().ToString("N"));public readonly VersionedControlStore Store;public readonly ControlStoreOwnerLease Owner;public readonly ControllerEffectFence Fence;public readonly ControlAttemptAddress Address;public CaseControlState State;static readonly string H=new('a',64);
  public Fixture(){var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="AtomicFence.FileOnly",coverage="Complete",exportRevision="Component",sourceSchemaSha256=H,sourceSnapshotSha256=H,writerAdmissionClosed=true,operations=Array.Empty<object>()}));Store=VersionedControlStore.Open(Root,inventory);Owner=Store.AcquireOwner(Guid.NewGuid(),0);var run=Guid.NewGuid();var now=DateTimeOffset.UtcNow;State=new(Current:new(run,1,Guid.NewGuid(),H,H,H,1,Owner.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,now,now,now.AddMinutes(1),new()),Effects:[new(Guid.NewGuid(),run,1,Owner.Epoch,"Prepare","Pending",now)]);Commit();Address=new(run,1,H,H,Owner.Epoch,Guid.NewGuid());Fence=new(Store,Owner);}
  public void Commit()=>Store.Commit(Owner,Store.Read().Revision,JsonSerializer.SerializeToNode(State,new JsonSerializerOptions{Converters={new JsonStringEnumConverter()}})!.AsObject());
  public string SnapshotFile(){var head=JsonNode.Parse(File.ReadAllBytes(Path.Combine(Root,"head.json")))!;return Path.Combine(Root,"snapshots",head["Sha256"]!.GetValue<string>()+".json");}
  public void Dispose(){Owner.Dispose();var path=Path.GetFullPath(Root);if(!path.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(path).StartsWith("ifm-atomic-fence-",StringComparison.Ordinal))throw new InvalidOperationException("Owned fixture only");Directory.Delete(path,true);}
 }
 [Fact]public void EachFencePerformsOneCompleteAtomicValidationAndOneStateDecode()
 {
  using var f=new Fixture();f.Fence.Require(f.Address,"Prepare");var reads=f.Store.CurrentReadMeasurements;var checks=ControllerEffectFence.Observe(f.Store);Assert.Equal(1,reads.Attempts);Assert.Equal(1,reads.FullEnvelopeReads);Assert.Equal(1,reads.Succeeded);Assert.Equal(1,checks.Calls);Assert.Equal(1,checks.StateDeserializations);Assert.Equal(1,checks.Succeeded);Assert.True(reads.TotalElapsedNanoseconds>0);Assert.True(checks.TotalElapsedNanoseconds>=reads.TotalElapsedNanoseconds);
 }
 [Fact]public void ChangedHeadStopOrCompletedIntentIsImmediatelyRejected()
 {
  using var f=new Fixture();f.Fence.Require(f.Address,"Prepare");f.State=f.State with{Current=f.State.Current! with{UserStopRequested=true}};f.Commit();Assert.Throws<CaseControlException>(()=>f.Fence.Require(f.Address,"Prepare"));f.State=f.State with{Current=f.State.Current! with{UserStopRequested=false},Effects=f.State.Effects!.Select(e=>e with{Status="Completed"}).ToArray()};f.Commit();Assert.Throws<CaseControlException>(()=>f.Fence.Require(f.Address,"Prepare"));Assert.Equal(3,f.Store.CurrentReadMeasurements.FullEnvelopeReads);
 }
 [Theory][InlineData("snapshot")][InlineData("inventory")][InlineData("headHash")][InlineData("headRevision")]
 public void TamperedHeadSnapshotOrInventoryCannotUsePreviouslyAuthorizedState(string target)
 {
  using var f=new Fixture();f.Fence.Require(f.Address,"Prepare");
  if(target is "snapshot" or "inventory"&&OperatingSystem.IsWindows())
  {
   var path=target=="snapshot"?f.SnapshotFile():Directory.GetFiles(Path.Combine(f.Root,"inventories"))[0];
   Assert.Throws<IOException>(()=>File.AppendAllText(path," ")); // Exact verified content is held deny-write/delete.
   f.Fence.Require(f.Address,"Prepare");Assert.Equal(0,f.Store.CurrentReadMeasurements.Failed);return;
  }
  if(target=="snapshot")File.AppendAllText(f.SnapshotFile()," ");else if(target=="inventory")File.AppendAllText(Directory.GetFiles(Path.Combine(f.Root,"inventories"))[0]," ");
  else{var path=Path.Combine(f.Root,"head.json");var head=JsonNode.Parse(File.ReadAllBytes(path))!;if(target=="headHash")head["Sha256"]=new string('b',64);else head["Revision"]=head["Revision"]!.GetValue<long>()+1;File.WriteAllText(path,head.ToJsonString());}
  Assert.ThrowsAny<Exception>(()=>f.Fence.Require(f.Address,"Prepare"));Assert.Equal(1,f.Store.CurrentReadMeasurements.Failed);Assert.Equal(1,ControllerEffectFence.Observe(f.Store).Failed);
 }
 [Fact]public void DisposedOrDifferentStoreOwnerCannotAuthorize()
 {
  using var f=new Fixture();using var other=new Fixture();Assert.Throws<ControlStoreException>(()=>f.Store.ReadCurrent(other.Owner));f.Owner.Dispose();Assert.Throws<ControlStoreException>(()=>f.Fence.Require(f.Address,"Prepare"));
 }
 [Fact]public void MutableReturnedJsonCannotChangeAnyFutureAuthorization()
 {
  using var f=new Fixture();var read=f.Store.ReadCurrent(f.Owner);read.State["Current"]!["UserStopRequested"]=true;var authorized=f.Fence.RequireAndRead(f.Address,"Prepare");Assert.False(authorized.Current!.UserStopRequested);var altered=authorized with{Current=authorized.Current with{UserStopRequested=true}};Assert.True(altered.Current.UserStopRequested);Assert.False(f.Fence.RequireAndRead(f.Address,"Prepare").Current!.UserStopRequested);
 }
 [Fact]public async Task ConcurrentCompletionCannotLeaveAStaleAuthorizationAfterCommit()
 {
  using var f=new Fixture();var readers=Enumerable.Range(0,4).Select(_=>Task.Run(()=>{for(var i=0;i<10;i++){try{f.Fence.Require(f.Address,"Prepare");}catch(CaseControlException){}}})).ToArray();f.State=f.State with{Effects=f.State.Effects!.Select(e=>e with{Status="Completed"}).ToArray()};f.Commit();await Task.WhenAll(readers);for(var i=0;i<10;i++)Assert.Throws<CaseControlException>(()=>f.Fence.Require(f.Address,"Prepare"));var stats=ControllerEffectFence.Observe(f.Store);Assert.Equal(stats.Calls,stats.Succeeded+stats.Failed);
 }
}
