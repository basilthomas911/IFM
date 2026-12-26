using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPresentationStreamOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace Ifm.SnapshotPresentationStreamOwner.UnitTests;
public sealed class FreshControllerStartTests
{
 [Fact] public async Task ActualPresentationPreflightAndSupervisedStartAcceptClosedProfileWithoutResources()
 {
  var parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);var root=Path.Combine(parent,"ifm-recorded-stream-start-"+Guid.NewGuid().ToString("N"));
  var hash=new string('a',64);
  try{
   var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="FreshNonexecutingControllerComponent",coverage="Complete",exportRevision="1",sourceSchemaSha256=hash,sourceSnapshotSha256=hash,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
   var store=VersionedControlStore.Open(root,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);
   var repo=new DirectoryInfo(AppContext.BaseDirectory);while(!Directory.Exists(Path.Combine(repo.FullName,".artifacts/sp17/owned-recorded-stream-component-v1-20261220T122335044977Z")))repo=repo.Parent??throw new DirectoryNotFoundException();
   var path=Path.Combine(repo.FullName,".artifacts/sp17/owned-recorded-stream-component-v1-20261220T122335044977Z/root-admission-DRAFT.json");var bytes=File.ReadAllBytes(path);
   var a=PresentationComponentValidation.ReadAdmission(new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes)),false) with{RootAdmitted=true}; // In-memory metadata only; no admitted artifact or effects.
   var profile=PresentationComponentProfile.Read(a.ComponentProfile);
   var source=Ifm.SnapshotNormalQualification.NormalAuditSourceArtifactReader.Read(a.SourceArtifact,a.InputRoot,profile.SourceProfile);
   using var budgets=new SnapshotControlSupervision(root,[new(source.Artifact.ExpectedCase.Sha256,profile.Manifest.Resources)],a.AdministrativeResources,()=>store.RequireCurrent(lease));
   var worker=new NoWorker();var controller=new CaseController(store,lease,new PresentationOwnedPreflight(a,profile),worker,new Authorization(),supervision:budgets);
   var state=await controller.ReadStatusAsync("component");Assert.Null(state.Current);Assert.True(store.Read().Revision>0);
   await controller.StartAsync(new(Guid.NewGuid(),state.Current?.Revision??0,new JsonObject{["schemaVersion"]=2,["caseSha256"]=source.Artifact.ExpectedCase.Sha256}),"component");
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
