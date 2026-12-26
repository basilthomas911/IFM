using Ifm.SnapshotNormalQualification;
using System.Collections.Concurrent;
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
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed record FinancialPretradeInfrastructurePins(WorkerPinnedFile Nats,WorkerPinnedFile ConsoleSignal,WorkerPinnedFile[] ConsoleDependencies,WorkerPinnedFile PostgresDump,WorkerPinnedFile PostgresRestore);
/// <summary>Actual W04 allocation and retirement, always fenced by the generic durable controller.</summary>
public sealed partial class FinancialPretradeW04Resources:IAsyncDisposable
{
 readonly VersionedControlStore store;readonly ControlStoreOwnerLease lease;readonly FinancialPretradeResourceProfile component;readonly FinancialPretradeInfrastructurePins pins;
 readonly string root,runtime,claims;readonly JsonObject config;readonly CaseOwnedResourceBackend backend;readonly CaseAccessSession cleanup;
 readonly ConcurrentDictionary<(Guid,long),CaseResourcePlan> plans=[];readonly ConcurrentDictionary<(Guid,long),CaseResourceBackendReceipt> receipts=[];readonly ConcurrentDictionary<(Guid,long),CaseAccessSession> sessions=[];
 readonly AsyncLocal<(CaseResourcePlan Plan,string Kind)?> current=new();readonly List<CaseOwnedProcessIdentity> infrastructure=[];
 public string RuntimeRoot=>runtime;
 public FinancialPretradeW04Resources(WorkerPinnedFile ownerConfiguration,VersionedControlStore store,ControlStoreOwnerLease lease,FinancialPretradeResourceProfile component,FinancialPretradeInfrastructurePins pins)
 {
  component.Validate();WorkerV2Files.Verify(ownerConfiguration);this.store=store;this.lease=lease;this.component=component;this.pins=pins;
  config=WorkerV2Files.ReadJson<JsonObject>(ownerConfiguration.Path,65536);
  if(Text("Schema")!="IFM.W04.PrivateComponentPostgres.v1"||config["OriginalClusterStarted"]!.GetValue<bool>())throw new InvalidDataException("NORMAL.OWNER.FRESH_PRIVATE_PG_REQUIRED");
  _=PostgresPort;
  root=Text("ComponentRoot");WorkerBridgeFiles.Owned(root,ownerConfiguration.Path);runtime=Path.Combine(root,"runtime");claims=Path.Combine(root,"claims");
  foreach(var pin in pins.ConsoleDependencies.Append(pins.ConsoleSignal).Append(pins.Nats).Append(pins.PostgresDump).Append(pins.PostgresRestore))WorkerV2Files.Verify(pin);
  cleanup=new(new(1,new(Guid.NewGuid(),1,lease.Epoch,new string('a',64),new string('a',64)),[new("owned-file","read",root,true),new("owned-file","write",root,true),new("nats-process","read",pins.ConsoleSignal.Path),new("nats-process","provision",pins.ConsoleSignal.Path),..pins.ConsoleDependencies.Select(p=>new CaseAccessRule("nats-process","read",p.Path))]),()=>store.RequireCurrent(lease));
  var environment=new CaseResourceEnvironmentProfile(2,Text("InfrastructureInstance"),runtime,claims);var authority=new CaseResourceAuthority(store,lease,environment);
  backend=new(new CaseResourceReservations(claims,authority),authority,CreateOptions());
 }
 int PostgresPort=>ValidatePostgresPort(config["Port"]?.GetValue<int>()??throw new InvalidDataException("NORMAL.OWNER.CONFIGURATION_REQUIRED:Port"));
 public static int ValidatePostgresPort(int port)=>port is >=1024 and <=65535?port:throw new InvalidDataException("PRETRADE.INFRA.POSTGRES_PORT_REQUIRED");
 string Text(string key)=>config[key]?.GetValue<string>()??throw new InvalidDataException("NORMAL.OWNER.CONFIGURATION_REQUIRED:"+key);
 void RecordProcess(Process process,WorkerPinnedFile expected)
 {
  WorkerV2Files.Verify(expected);if(process.HasExited||Path.GetFullPath(process.MainModule?.FileName??"")!=Path.GetFullPath(expected.Path))throw new InvalidDataException("NORMAL.OWNER.PROCESS_IDENTITY");
  lock(infrastructure){if(infrastructure.Count>=128)throw new InvalidDataException("NORMAL.OWNER.PROCESS_BOUND");infrastructure.Add(new(process.Id,process.StartTime.ToUniversalTime().Ticks,expected.Path,expected.Sha256,false));}
 }
 void RequireAccess(string capability,string destination,string mode){var scope=current.Value??throw new InvalidDataException("NORMAL.OWNER.ACCESS_SCOPE_REQUIRED");sessions[(scope.Plan.Attempt.RunId,scope.Plan.Attempt.Generation)].Require(capability,destination,mode);}
 public IDisposable Enter(CaseResourcePlan plan,string effect){var previous=current.Value;current.Value=(plan,effect);return new Scope(()=>current.Value=previous);}
 sealed class Scope(Action action):IDisposable{Action? release=action;public void Dispose()=>Interlocked.Exchange(ref release,null)?.Invoke();}
 public CaseResourcePlan Plan(ControlAttemptAddress address)=>plans.TryGetValue((address.RunId,address.Generation),out var p)?p with{Attempt=address}:throw new InvalidDataException("NORMAL.OWNER.PLAN_REQUIRED");
 public CaseAccessSnapshot[] AccessEvidence=>sessions.Values.Select(s=>s.Snapshot()).ToArray();
 public async ValueTask DisposeAsync(){await backend.DisposeAsync();cleanup.Dispose();foreach(var session in sessions.Values)session.Dispose();}
}
