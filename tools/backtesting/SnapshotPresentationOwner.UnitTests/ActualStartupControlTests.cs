using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPresentationOwner;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace SnapshotPresentationOwner.UnitTests;
public sealed class ActualStartupControlTests
{
 [Theory][InlineData(false)][InlineData(true)]public async Task ActualAdvanceSeparatesStrictStartupFromRunningAndHonorsSealOrEpoch(bool staleEpoch)
 {
  var temp=Path.GetFullPath(Path.GetTempPath());var root=Path.Combine(temp,"ifm-presentation-startup-"+Guid.NewGuid().ToString("N"));
  try{
   var repo=new DirectoryInfo(AppContext.BaseDirectory);while(!Directory.Exists(Path.Combine(repo.FullName,".artifacts/sp17/owned-presentation-component-v5-20261220T082748546111Z")))repo=repo.Parent??throw new DirectoryNotFoundException();
   var ap=Path.Combine(repo.FullName,".artifacts/sp17/owned-presentation-component-v5-20261220T082748546111Z/root-admission-DRAFT.json");var raw=File.ReadAllBytes(ap);var a=PresentationComponentValidation.ReadAdmission(new(ap,raw.Length,WorkerV2Files.Hash(raw)),false)with{RootAdmitted=true}; // Controlled metadata only; no admitted artifact, process or resource.
   var profile=PresentationComponentProfile.Read(a.ComponentProfile);var source=Ifm.SnapshotNormalQualification.NormalAuditSourceArtifactReader.Read(a.SourceArtifact,a.InputRoot,profile.SourceProfile);
   var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="ControlledPresentationStartupOnly",coverage="Complete",exportRevision="1",sourceSchemaSha256=new string('a',64),sourceSnapshotSha256=new string('a',64),writerAdmissionClosed=true,operations=Array.Empty<object>()}));
   var store=VersionedControlStore.Open(root,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);using var budgets=new SnapshotControlSupervision(root,[new(source.Artifact.ExpectedCase.Sha256,profile.Manifest.Resources)],a.AdministrativeResources,()=>store.RequireCurrent(lease));
   await using var boundary=new StartupBoundary(root,lease,inventory,budgets);var controller=new CaseController(store,lease,new PresentationOwnedPreflight(a,profile),boundary,new Authorization(),supervision:budgets);
   await controller.StartAsync(new(Guid.NewGuid(),0,new JsonObject{["schemaVersion"]=2,["caseSha256"]=source.Artifact.ExpectedCase.Sha256}),"component");var accepted=(await controller.ReadStatusAsync("component")).Current!;
   await controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,"component");
   var observed=await controller.ReadStatusAsync("component");Assert.True(observed.Current!.Phase==ControlPhase.Running,JsonSerializer.Serialize(observed));Assert.True(boundary.StartupValidated);Assert.True(boundary.RunningRejectedDuringLaunch);Assert.NotNull(boundary.RunningWait);await boundary.RunningWait!;boundary.Control!.Require();
   Assert.Throws<InvalidDataException>(()=>boundary.Control.RequireStartup());
   if(staleEpoch){var old=lease.Epoch;lease.Dispose();using var next=store.AcquireOwner(Guid.NewGuid(),old);await WaitStopped(boundary.Control);Assert.ThrowsAny<Exception>(()=>boundary.Control.Require());}
   else{WorkerV2Files.WriteImmutable(Path.Combine(boundary.Protocol,"seal.json"),new{ControlledComponentSeal=true});await WaitStopped(boundary.Control);Assert.ThrowsAny<OperationCanceledException>(()=>boundary.Control.Require());}
   Assert.Equal(0,boundary.ResourceOrBusinessCalls);
  }finally{if(!Path.GetFullPath(root).StartsWith(temp,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();if(Directory.Exists(root))Directory.Delete(root,true);}
 }
 static async Task WaitStopped(PresentationControl c){using var finite=new CancellationTokenSource(TimeSpan.FromSeconds(2));while(!c.Stop.IsCancellationRequested){await Task.Delay(10,finite.Token);}}
 sealed class Authorization:ICaseControlAuthorization{public ValueTask AuthorizeAsync(string c,ControlPermission p,CancellationToken t){t.ThrowIfCancellationRequested();return ValueTask.CompletedTask;}}
 sealed class StartupBoundary(string root,ControlStoreOwnerLease lease,LegacyControlInventory inventory,SnapshotControlSupervision budgets):ICaseControlWorkerBoundary,IAsyncDisposable
 {
  public bool SupportsEpochFenceAndFinalCut=>true;public PresentationControl? Control;public Task? RunningWait;public bool StartupValidated,RunningRejectedDuringLaunch;public int ResourceOrBusinessCalls;public string Protocol=>Path.Combine(root,"controlled-startup-protocol");
  public Task PrepareAsync(ControlAttemptAddress a,JsonObject i,CancellationToken t){t.ThrowIfCancellationRequested();return Task.CompletedTask;}
  public Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress a,CancellationToken t){
   var token=Guid.NewGuid();Directory.CreateDirectory(Protocol);var manifest=new PresentationControlManifest(1,"NormalPresentationComponentControl.v1",new(a.RunId,a.Generation,budgets.Find(a.RunId,a.Generation)!.Identity.StartOperationId,a.SubmittedRequestSha256,a.ResolvedCaseSha256,root,inventory.Sha256,inventory.AdmissionPolicySha256),lease.ControllerId,lease.Epoch,token,Protocol,WorkerV2Files.CurrentProcess());var path=Path.Combine(Protocol,"control.json");WorkerV2Files.WriteImmutable(path,manifest);var bytes=File.ReadAllBytes(path);
   Control=new(new(path,bytes.Length,WorkerV2Files.Hash(bytes)),budgets.Find(a.RunId,a.Generation)!.Owner,root);Control.RequireStartup();StartupValidated=true;var old=Assert.Throws<InvalidDataException>(()=>Control.Require());Assert.Equal("WORKER.V2.NOT_RUNNING",old.Message);RunningRejectedDuringLaunch=true;RunningWait=Control.WaitForRunningAsync(t);Assert.False(RunningWait.IsCompleted);
   return Task.FromResult(new ControlledWorkerIdentity(token,Environment.ProcessId,DateTimeOffset.UtcNow,new('a',64),"CaseWorkerEpochFence.v2"));
  }
  Exception Forbidden(){ResourceOrBusinessCalls++;return new InvalidOperationException("No resources/business/financial effects in startup component");}
  public Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress a,ControlledWorkerIdentity? w,ControlCloseReason r,CancellationToken t)=>throw Forbidden();
  public Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress a,WorkerCloseReceipt c,CancellationToken t)=>throw Forbidden();
  public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress a,ControlledWorkerIdentity? w,CancellationToken t)=>throw Forbidden();
  public Task ResetFreshAsync(ControlAttemptAddress a,CancellationToken t)=>throw Forbidden();
  public async ValueTask DisposeAsync(){if(Control is not null)await Control.DisposeAsync();}
 }
}
