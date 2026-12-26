using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotControllerProbe;
internal sealed partial class PrivateControllerEnvironment:IAsyncDisposable
{
 readonly ControllerEvidencePolicy evidencePolicy;readonly JsonObject config;readonly string root,runtime,reservationsRoot,evidencePath;readonly SnapshotRuntimeProfileBinding binding;readonly EsDailySnapshotCase authored;readonly EsDailyCanonicalLimits limits;
 readonly NpgsqlConnectionStringBuilder administrator;readonly CaseResourceEnvironmentProfile profile;readonly CaseOwnedResourceBackend backend;readonly SnapshotPreflightArtifacts artifacts;
 readonly Dictionary<(Guid,long),CaseResourcePlan> plans=[];readonly Dictionary<(Guid,long),CaseResourceBackendReceipt> receipts=[];
 readonly Dictionary<(Guid,long),SnapshotRunProfileOwner> profileOwners=[];readonly Dictionary<(Guid,long),CaseAccessSession> access=[];
 readonly AsyncLocal<(CaseResourcePlan Plan,string Kind)?> currentAccess=new();readonly List<object> evidence=[];
 readonly Dictionary<(Guid,long),IDisposable> monitors=[];
 public Func<ControlAttemptAddress,AttemptSupervisor>? BudgetOwner{get;set;}
 public string ControlRoot{get;}public VersionedControlStore Store{get;}public ControlStoreOwnerLease Lease{get;}public LegacyControlInventory Inventory{get;}
 public IReadOnlyList<object> Evidence=>evidence.ToArray();
 public CaseAccessSnapshot[] AccessObservations=>access.Values.Select(session=>session.Snapshot()).ToArray();
 public PrivateControllerEnvironment(string ownerPath,string evidencePath,SnapshotRuntimeProfileBinding binding,EsDailySnapshotCase authored,EsDailyCanonicalLimits limits,SnapshotPreflightArtifacts artifacts,WorkerPinnedFile? evidencePolicyPin=null)
 {
  evidencePolicy=ControllerEvidencePolicy.Load(evidencePolicyPin,binding.Resources);
  evidence.Add(new{Kind="PinnedControllerEvidencePolicy",Pin=evidencePolicyPin,Policy=evidencePolicy,ResourceSha256=binding.Resources.Sha256});
  ownerPath=Path.GetFullPath(ownerPath);this.evidencePath=evidencePath;this.binding=binding;this.authored=authored;this.limits=limits;this.artifacts=artifacts;
  config=WorkerV2Files.ReadJson<JsonObject>(ownerPath,65536);if(Text("Schema")!="IFM.W04.PrivateComponentPostgres.v1"||config["OriginalClusterStarted"]!.GetValue<bool>())throw new InvalidDataException("Fresh private native infrastructure proof required");
  root=Text("ComponentRoot");WorkerBridgeFiles.Owned(root,ownerPath);WorkerBridgeFiles.Owned(root,evidencePath);WorkerBridgeFiles.RequireNoLinks(root);
  runtime=Path.Combine(root,"runtime");reservationsRoot=Path.Combine(root,"claims");ControlRoot=Path.Combine(root,"controller-"+Path.GetFileNameWithoutExtension(evidencePath));
  if(Directory.Exists(ControlRoot))throw new IOException("A fresh controller namespace is required");
  var h=WorkerV2Files.Hash(System.Text.Encoding.UTF8.GetBytes("Explicit empty inventory for this new isolated snapshot controller namespace only"));
  Inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="NewIsolatedSnapshotController_NoHistoricalInventoryClaim",coverage="Complete",exportRevision="SnapshotController.v1",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
  Store=VersionedControlStore.Open(ControlRoot,Inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);
  profile=new(2,Text("InfrastructureInstance"),runtime,reservationsRoot);
  WorkerBridgeFiles.Owned(root,Text("AdministratorSecretFile"));
  administrator=new(){Host="127.0.0.1",Port=15432,Database="postgres",Username=Text("Administrator"),Password=File.ReadAllText(Text("AdministratorSecretFile")),Pooling=false,Timeout=5,CommandTimeout=5};
  backend=CreateBackend();
 }
 string Text(string key)=>config[key]!.GetValue<string>();
 static WorkerPinnedFile Pin(string path)=>ControllerPackages.Pin(path);
 CaseResourcePlan Plan(ControlAttemptAddress address)=>plans.TryGetValue((address.RunId,address.Generation),out var value)?value with{Attempt=address}:throw new InvalidDataException("SNAPSHOT.CONTROLLER.OWNED_PLAN_REQUIRED");
 AttemptSupervisor Owner(ControlAttemptAddress address)=>BudgetOwner?.Invoke(address)??throw new InvalidDataException("SNAPSHOT.CONTROLLER.ORIGINAL_BUDGET_REQUIRED");
 public async Task WriteEvidenceAsync(object value){if(File.Exists(evidencePath))throw new IOException("Evidence cannot be overwritten");var bytes=ControllerEvidenceGuards.SerializeOriginal("WorkerFinalization",value,evidencePolicy.MaximumOriginalBytes);WorkerV2Files.WriteImmutableBytes(evidencePath,bytes);await Task.CompletedTask;}
 public void StopResourceMonitoring(){foreach(var monitor in monitors.Values)monitor.Dispose();monitors.Clear();}
 public async ValueTask DisposeAsync(){StopResourceMonitoring();await backend.DisposeAsync();foreach(var owner in profileOwners.Values)owner.Dispose();foreach(var session in access.Values)session.Dispose();Lease.Dispose();}
}
