using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace Ifm.SnapshotControllerProbe.UnitTests;
public sealed class FreshControllerStartTests
{
 [Fact] public async Task FreshOwnerStoreRevisionIsNotTheExpectedAttemptRevision()
 {
  var parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);var root=Path.Combine(parent,"ifm-start-revision-"+Guid.NewGuid().ToString("N"));
  var hash=new string('a',64);
  try{
   var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="FreshNonexecutingControllerComponent",coverage="Complete",exportRevision="1",sourceSchemaSha256=hash,sourceSnapshotSha256=hash,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
   var store=VersionedControlStore.Open(root,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);
   var worker=new NoWorker();var controller=new CaseController(store,lease,new Preflight(),worker,new Authorization());
   var state=await controller.ReadStatusAsync("component");Assert.Null(state.Current);Assert.True(store.Read().Revision>0);
   var rejected=await Assert.ThrowsAsync<CaseControlException>(()=>controller.StartAsync(new(Guid.NewGuid(),store.Read().Revision,new JsonObject()),"component"));Assert.Equal("CONTROL.REVISION_CONFLICT",rejected.Code);
   await controller.StartAsync(new(Guid.NewGuid(),ControllerEvidenceGuards.ExpectedAttemptRevision(state),new JsonObject()),"component");
   Assert.Equal(ControlPhase.Accepted,(await controller.ReadStatusAsync("component")).Current!.Phase);Assert.Equal(0,worker.EffectCalls);
  }finally{
   if(!Path.GetFullPath(root).StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Temporary scope changed");
   if(Directory.Exists(root))Directory.Delete(root,true);
  }
 }
 sealed class Authorization:ICaseControlAuthorization{public ValueTask AuthorizeAsync(string c,ControlPermission p,CancellationToken t){t.ThrowIfCancellationRequested();return ValueTask.CompletedTask;}}
 sealed class Preflight:ICaseControlPreflight{public Task<QualifiedControlCase> VerifyAsync(JsonObject i,CancellationToken t)=>Task.FromResult(new QualifiedControlCase(new('a',64),new('b',64),DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddHours(1)));}
 sealed class NoWorker:ICaseControlWorkerBoundary
 {
  public bool SupportsEpochFenceAndFinalCut=>true;public int EffectCalls;
  Exception Forbidden(){EffectCalls++;return new InvalidOperationException("No worker or resource effect allowed in Start component");}
  public Task PrepareAsync(ControlAttemptAddress a,JsonObject i,CancellationToken t)=>throw Forbidden();
  public Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress a,CancellationToken t)=>throw Forbidden();
  public Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress a,ControlledWorkerIdentity? w,ControlCloseReason r,CancellationToken t)=>throw Forbidden();
  public Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress a,WorkerCloseReceipt c,CancellationToken t)=>throw Forbidden();
  public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress a,ControlledWorkerIdentity? w,CancellationToken t)=>throw Forbidden();
  public Task ResetFreshAsync(ControlAttemptAddress a,CancellationToken t)=>throw Forbidden();
 }
}
