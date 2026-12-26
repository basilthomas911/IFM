using Ifm.SnapshotNormalQualification;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
/// <summary>Actual audit-component child. Never claims full normal application readiness.</summary>
public sealed partial class PreparationOwnedProcessBoundary:ICaseControlWorkerBoundary,IAsyncDisposable
{
 sealed class Child(CaseResourcePlan plan,Guid token,string protocol,WorkerPinnedFile invocation)
 {
  public CaseResourcePlan Plan=plan;public Guid Token=token;public string Protocol=protocol;public WorkerPinnedFile Invocation=invocation;
  public Process? Process;public WorkerProcessIdentity? Actual;public Task<PreparationConsoleCaptureEvidence>? Stdout,Stderr;public CancellationTokenSource LogStop=new();public ControlledWorkerIdentity? Identity;
  public string Evidence=>Path.Combine(Protocol,"normal-preparation-evidence.json");public string Exit=>Path.Combine(Protocol,"normal-preparation-os-exit.json");
  public PreparationInvocationEvidence? Result;public CaseResourceRetirementEvidence? Preserved;public WorkerCloseReceipt? Closed;
 }
 readonly VersionedControlStore store;readonly ControlStoreOwnerLease lease;readonly LegacyControlInventory inventory;readonly SnapshotControlSupervision budgets;
 readonly PreparationW04Resources resources;readonly PreparationOwnerAdmission admission;readonly PreparationComponentProfile component;readonly string controlRoot;
 readonly ConcurrentDictionary<(Guid,long),Child> children=[];readonly SemaphoreSlim serial=new(1,1);
 public bool SupportsEpochFenceAndFinalCut=>true;
 public PreparationOwnedProcessBoundary(string controlRoot,VersionedControlStore store,ControlStoreOwnerLease lease,LegacyControlInventory inventory,SnapshotControlSupervision budgets,PreparationW04Resources resources,PreparationOwnerAdmission admission,PreparationComponentProfile component)
 {this.controlRoot=controlRoot;this.store=store;this.lease=lease;this.inventory=inventory;this.budgets=budgets;this.resources=resources;this.admission=admission;this.component=component;}
 void Fence(ControlAttemptAddress at,string kind)=>new ControllerEffectFence(store,lease).Require(at,kind);
 Child Require(ControlAttemptAddress at)=>children.GetValueOrDefault((at.RunId,at.Generation))??throw new InvalidDataException("NORMAL.OWNER.CHILD_PLAN_REQUIRED");
 static WorkerPinnedFile Pin(string path)=>new(Path.GetFullPath(path),new FileInfo(path).Length,WorkerV2Files.Hash(WorkerV2Files.Read(path,67108864)));
 public async Task PrepareAsync(ControlAttemptAddress at,JsonObject inputs,CancellationToken token)
 {
  Fence(at,"Prepare");var receipt=await resources.PrepareAsync(at,token);Fence(at,"Prepare");var plan=resources.Plan(at);var directory=Path.Combine(plan.Validate().MutableDirectory,"normal-preparation-protocol");CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);
  var source=PreparationInputs.Read(admission.SourceArtifact,admission.InputRoot,component);
  var baseline=await resources.InspectAsync(at,"Prepare",source.Recipe,component.Limits,token);
  PreparationFreshBaseline.Require(baseline);
  WorkerV2Files.WriteImmutable(Path.Combine(directory,"owned-initial-baseline.json"),baseline);
  var budget=budgets.WriteWorkerPins(at.RunId,at.Generation);var worker=Guid.NewGuid();
  WorkerV2Files.WriteImmutable(Path.Combine(directory,"runtime-bindings.json"),plan.Bindings);WorkerV2Files.WriteImmutable(Path.Combine(directory,"provisioning.json"),receipt);
  var control=new PreparationControlManifest(1,"PreparationComponentControl.v1",new(at.RunId,at.Generation,budgets.Find(at.RunId,at.Generation)!.Identity.StartOperationId,at.SubmittedRequestSha256,at.ResolvedCaseSha256,controlRoot,inventory.Sha256,inventory.AdmissionPolicySha256),lease.ControllerId,lease.Epoch,worker,directory,WorkerV2Files.CurrentProcess());
  var controlPath=Path.Combine(directory,"control.json");WorkerV2Files.WriteImmutable(controlPath,control);
  var invocation=new PreparationInvocationManifest(1,"PreparationInvocation.v1",true,admission.InputRoot,admission.NormalEnvironment,"NoFinancialAccount."+plan.Validate().NamespaceKey,admission.ComponentProfile,admission.ChildPackage,Pin(Path.Combine(directory,"runtime-bindings.json")),Pin(Path.Combine(directory,"provisioning.json")),budget.Identity,admission.SourceArtifact,Pin(controlPath));
  var invocationPath=Path.Combine(directory,"invocation.json");WorkerV2Files.WriteImmutable(invocationPath,invocation);Fence(at,"Prepare");
  if(!children.TryAdd((at.RunId,at.Generation),new(plan,worker,directory,Pin(invocationPath))))throw new InvalidDataException("NORMAL.OWNER.PREPARE_REPLAY_FORBIDDEN");
 }
 public async ValueTask DisposeAsync(){foreach(var child in children.Values){if(child.Process is not null&&!child.Process.HasExited)throw new InvalidOperationException("NORMAL.OWNER.UNJOINED_CHILD_RETAINED");child.Process?.Dispose();}serial.Dispose();await Task.CompletedTask;}
}
