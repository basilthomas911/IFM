using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed record OwnedRetirementManifestSelection(Guid RunId,long Generation,ControlPinnedFile Manifest);
public sealed record OwnedResourceHostConfiguration(int Version,string ReservationRoot,string PrivateInfrastructureRoot,string ExpectedPostgresSystemIdentifier,
 string ExpectedPostgresDataDirectory,ControlPinnedFile InfrastructureMarker,ControlPinnedFile PostgresHba,ControlPinnedFile AdministratorSecret,
 WorkerPinnedFile PostgresDumpExecutable,WorkerPinnedFile PostgresRestoreExecutable,WorkerPinnedFile NatsExecutable,WorkerPinnedFile ConsoleSignalExecutable,CaseResourceProcessPin[] ConsoleSignalClosedDependencies,
 OwnedNormalCaseSelection[] CaseSelections,OwnedRetirementManifestSelection[] RetirementManifests,OwnedRuntimeNatsContract[]? RuntimeNatsContracts=null,ControlPinnedFile? PostgresProcessOwner=null);

/// <summary>Backend composition only. Never starts PostgreSQL or IFM. The separately qualified normal package/access gate remains mandatory.</summary>
public sealed partial class OwnedResourceHostComposition : IAsyncDisposable
{
 readonly VersionedControlStore store;readonly ControlStoreOwnerLease owner;readonly OwnedResourceHostConfiguration config;readonly NormalWorkerBackendConfiguration worker;
 readonly OwnedNormalCaseCatalog catalog;readonly CaseOwnedResourceBackend backend;readonly Dictionary<(Guid,long,long,string),CaseAccessSession> sessions=[];
 readonly Dictionary<Guid,OwnedNormalCaseSnapshot> snapshots=[];readonly Dictionary<(Guid,long),CaseResourcePreservationManifest> retirements;readonly List<(int Pid,long StartedTicks)> infrastructure=[];readonly string administrator;readonly string supervisionEvidenceRoot;readonly PersistedControlSupervision supervision;readonly Dictionary<(Guid,long),OwnedWorkerSupervisionPins> supervisionPins=[];
 public OwnedNormalWorkerLaunchFactory Factory{get;}
 OwnedResourceHostComposition(VersionedControlStore store,ControlStoreOwnerLease owner,string controlNamespace,NormalWorkerBackendConfiguration worker,ControlCaseCatalogEntry[] cases,OwnedResourceHostConfiguration config,string admin,Dictionary<(Guid,long),CaseResourcePreservationManifest> retirements,PersistedControlSupervision supervision,CaseOwnedProcessIdentity postgresProcess)
 {
  supervisionEvidenceRoot=Path.Combine(controlNamespace,"supervision");this.supervision=supervision;this.store=store;this.owner=owner;this.config=config;this.worker=worker;this.retirements=retirements;administrator=new NpgsqlConnectionStringBuilder(admin).Username??throw new ArgumentException("Explicit administrator identity required.");
  catalog=new(config.CaseSelections);var profile=new CaseResourceEnvironmentProfile(2,worker.InfrastructureInstance,worker.RuntimeStateRoot,config.ReservationRoot);var authority=new CaseResourceAuthority(store,owner,profile);var reservations=new CaseResourceReservations(config.ReservationRoot,authority);
  backend=new(reservations,authority,new(){PostgresProcessIdentity=postgresProcess,RemainingMandatoryOriginalBytesForPlan=p=>diskEstimates.TryGetValue((p.Attempt.RunId,p.Attempt.Generation),out var estimate)?estimate.OriginalBytes:2147483648L,RuntimeConnectionLimitForPlan=p=>RequiredBudget(p.Attempt).Owner.Profile.DatabaseConnections,PostgresAdministratorConnectionString=admin,ExpectedPostgresSystemIdentifier=config.ExpectedPostgresSystemIdentifier,PrivateInfrastructureRoot=config.PrivateInfrastructureRoot,ExpectedPostgresDataDirectory=config.ExpectedPostgresDataDirectory,InfrastructureMarkerPath=config.InfrastructureMarker.Path,InfrastructureMarkerSha256=config.InfrastructureMarker.Sha256,PostgresHbaFile=config.PostgresHba.Path,InitialPostgresHbaSha256=config.PostgresHba.Sha256,PostgresDumpExecutable=config.PostgresDumpExecutable.Path,PostgresDumpExecutableSha256=config.PostgresDumpExecutable.Sha256,PostgresRestoreExecutable=config.PostgresRestoreExecutable.Path,PostgresRestoreExecutableSha256=config.PostgresRestoreExecutable.Sha256,NatsExecutable=config.NatsExecutable.Path,NatsExecutableSha256=config.NatsExecutable.Sha256,ConsoleSignalExecutable=config.ConsoleSignalExecutable.Path,ConsoleSignalExecutableSha256=config.ConsoleSignalExecutable.Sha256,ConsoleSignalClosedDependencies=config.ConsoleSignalClosedDependencies,AuthorizeInfrastructureCleanupAccess=CleanupAccess,AuthorizeAccess=(cap,path,mode)=>Session(CurrentAddress(),CurrentKind()).Require(cap,path,mode),SuperviseInfrastructureProcess=p=>{lock(infrastructure)infrastructure.Add((p.Id,p.StartTime.ToUniversalTime().Ticks));}});
  Factory=new(store,owner,controlNamespace,worker,cases,async(a,ct)=>{var s=await catalog.GetAsync(a,ct);snapshots[a.RunId]=s;return s;},p=>{_=Session(p.Attempt,CurrentKind());return backend;},PreserveAsync,(a,cap,path,mode)=>Session(a,CurrentKind()).Require(cap,path,mode),(a,b)=>JsonSerializer.SerializeToNode(BuildRuntimePolicy(a,b))!.AsObject(),supervision,PrepareSupervisionAsync,ObserveResourcesAsync);
 }
 public static async Task<OwnedResourceHostComposition> CreateAsync(VersionedControlStore store,ControlStoreOwnerLease owner,string controlNamespace,NormalWorkerBackendConfiguration worker,ControlCaseCatalogEntry[] cases,OwnedResourceHostConfiguration config,PersistedControlSupervision supervision,CancellationToken token=default)
 {
  if(config.Version!=2||config.CaseSelections.Length!=cases.Length||config.CaseSelections.Any(x=>!cases.Contains(x.Catalog))||!Path.IsPathFullyQualified(config.ReservationRoot)||!Path.IsPathFullyQualified(config.PrivateInfrastructureRoot))throw new ArgumentException("Explicit complete backend owned resource configuration required.");
  foreach(var pin in new[]{config.PostgresDumpExecutable,config.PostgresRestoreExecutable,config.NatsExecutable,config.ConsoleSignalExecutable})await WorkerBridgeFiles.VerifyPinAsync(pin,token);
  foreach(var dependency in config.ConsoleSignalClosedDependencies)await WorkerBridgeFiles.VerifyPinAsync(new(dependency.Path,dependency.Bytes,dependency.Sha256),token);
  foreach(var pin in new[]{config.InfrastructureMarker,config.PostgresHba})_=await ReadPinnedAsync(pin,token);
  RequirePrivate(config.AdministratorSecret.Path);var secret=await ReadPinnedAsync(config.AdministratorSecret,token);var json=StrictControlJson.Parse(secret);if(json.Count!=1||json["PostgresAdministratorConnectionString"] is not JsonValue value||!value.TryGetValue<string>(out var admin))throw new ArgumentException("Exact private administrator secret manifest required.");
  var parsed=new NpgsqlConnectionStringBuilder(admin);if(parsed.Host!="127.0.0.1"||parsed.Port!=15432||parsed.Database!="postgres"||string.IsNullOrWhiteSpace(parsed.Username)||string.IsNullOrWhiteSpace(parsed.Password))throw new ArgumentException("Selected isolated administrator destination required.");
  var retirements=new Dictionary<(Guid,long),CaseResourcePreservationManifest>();foreach(var selection in config.RetirementManifests){var bytes=await ReadPinnedAsync(selection.Manifest,token);var manifest=JsonSerializer.Deserialize<CaseResourcePreservationManifest>(bytes,WorkerBridgeFiles.Json)??throw new InvalidDataException("RESOURCE.HOST.RETIREMENT_INVALID");if(manifest.RunId!=selection.RunId||manifest.Generation!=selection.Generation||!retirements.TryAdd((selection.RunId,selection.Generation),manifest))throw new InvalidDataException("RESOURCE.HOST.RETIREMENT_SUBJECT_INVALID");}
  if(config.PostgresProcessOwner is null)throw new InvalidDataException("SUPERVISION.POSTGRES_PROCESS_PIN_REQUIRED");
  var processOwner=StrictControlJson.Parse(await ReadPinnedAsync(config.PostgresProcessOwner,token));
  if(processOwner["DataDirectory"]?.GetValue<string>()!=config.ExpectedPostgresDataDirectory||processOwner["PostgresSystemIdentifier"]?.GetValue<string>()!=config.ExpectedPostgresSystemIdentifier)throw new InvalidDataException("SUPERVISION.POSTGRES_OWNER_SCOPE");
  var postgresProcess=new CaseOwnedProcessIdentity(processOwner["ProcessId"]!.GetValue<int>(),processOwner["StartedUtcTicks"]!.GetValue<long>(),processOwner["ExecutablePath"]!.GetValue<string>(),processOwner["ExecutableSha256"]!.GetValue<string>());
  return new(store,owner,controlNamespace,worker,cases,config,admin,retirements,supervision,postgresProcess);
 }
 ControlAttemptAddress CurrentAddress(){store.RequireCurrent(owner);var a=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current??throw new InvalidDataException("RESOURCE.HOST.NO_CURRENT_ATTEMPT");return new(a.RunId,a.Generation,a.SubmittedRequestSha256,a.ResolvedCaseSha256,owner.Epoch);}
 string CurrentKind(){var state=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)!;var pending=(state.Effects??[]).Where(x=>x.ControllerEpoch==owner.Epoch&&x.Status=="Pending"&&x.Kind is "Prepare" or "ResetFresh").ToArray();if(pending.Length!=1)throw new InvalidDataException("RESOURCE.HOST.UNIQUE_EFFECT_REQUIRED");return pending[0].Kind;}
 CaseAccessSession Session(ControlAttemptAddress a,string kind)
 {
  var key=(a.RunId,a.Generation,owner.Epoch,kind);if(sessions.TryGetValue(key,out var s))return s;
  var b=new RuntimeBindingRequest(a.RunId,a.Generation,a.SubmittedRequestSha256,worker.InfrastructureInstance,worker.RuntimeStateRoot,"127.0.0.1",15432,"nats://127.0.0.1:14222","postgres-runtime","nats-runtime","resource-namespace");
  return sessions[key]=new(BuildPolicy(a,b),()=>{new ControllerEffectFence(store,owner).Require(a,kind);if(kind=="Prepare")RequiredBudget(a).Owner.RequireAdmission();});
 }
 CaseAccessPolicy BuildRuntimePolicy(ControlAttemptAddress a,RuntimeBindingRequest binding)
 {
  if(!snapshots.TryGetValue(a.RunId,out var snapshot)||config.RuntimeNatsContracts is not{Length:>0} subjects)throw new InvalidDataException("RESOURCE.HOST.RUNTIME_SUBJECT_ROSTER_REQUIRED");
  var envelope=new ReplayRuntimeBindingCompiler().Compile(snapshot.Package,snapshot.Resolved,snapshot.Coverage,binding);
  var inventory=WorkerRuntimePackageInventory.ReadAndVerify(worker.PackageManifest);
  WorkerV2Files.Verify(worker.PackageManifest);using var package=JsonDocument.Parse(WorkerV2Files.Read(worker.PackageManifest.Path,16*1024*1024));
  WorkerV2Files.RejectDuplicateProperties(System.Text.Encoding.UTF8.GetBytes(package.RootElement.GetRawText()));
  if(!package.RootElement.TryGetProperty("RuntimeNatsRoster",out var selection))throw new InvalidDataException("RESOURCE.HOST.PACKAGE_ROSTER_REQUIRED");
  var pin=selection.Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)??throw new InvalidDataException("RESOURCE.HOST.PACKAGE_ROSTER_REQUIRED");
  WorkerV2Files.Within(Path.GetDirectoryName(worker.PackageManifest.Path)!,pin.Path);WorkerV2Files.Verify(pin);
  var workerDirectory=Path.GetDirectoryName(Path.GetFullPath(worker.Assembly.Path))!;
  var producer=inventory.Single(p=>Path.GetFullPath(p.Path).Equals(Path.Combine(workerDirectory,"TomasAI.IFM.Framework.Messaging.Nats.dll"),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal));
  var rosterBytes=WorkerV2Files.Read(pin.Path,4*1024*1024);if(rosterBytes.LongLength!=pin.Bytes||WorkerV2Files.Hash(rosterBytes)!=pin.Sha256)throw new InvalidDataException("RESOURCE.HOST.ROSTER_CHANGED");
  var qualified=OwnedRuntimeNatsRoster.Verify(rosterBytes,producer,subjects);
  var selectedBudgetPins=supervisionPins.TryGetValue((a.RunId,a.Generation),out var physicalPins)?new[]{physicalPins.Profile,physicalPins.Identity,physicalPins.Ordering.Profile,physicalPins.Plan!}:throw new InvalidDataException("SUPERVISION.RUNTIME_PINS_REQUIRED");
  var reads=inventory.Concat(selectedBudgetPins).Concat(new[]{worker.PackageManifest,worker.ConfigurationFiles!.Application,worker.ConfigurationFiles.Development,pin}).Distinct().ToArray();
  return OwnedRuntimeAccessPolicyBuilder.Build(a,envelope,reads,qualified);
 }
 CaseAccessPolicy BuildPolicy(ControlAttemptAddress a,RuntimeBindingRequest binding)
 {
  var t=binding.Validate();var rules=new List<CaseAccessRule>();void Exact(string cap,string path,params string[] modes){foreach(var mode in modes)rules.Add(new(cap,mode,path));}void Tree(string path){foreach(var mode in new[]{"Read","Write","Provision","Retire"})rules.Add(new("owned-file",mode,path,true));}
  Tree(t.MutableDirectory);Tree(Path.Combine(config.ReservationRoot,"owned-backends",t.NamespaceKey));Tree(Path.Combine(config.ReservationRoot,"nats-infrastructure",worker.InfrastructureInstance));
  Exact("prepared-resource-metadata",Path.Combine(config.ReservationRoot,"owned-backends",t.NamespaceKey,"generation-metadata.json"),"Read");
  Exact("owned-file",config.InfrastructureMarker.Path,"Read");Exact("owned-file",config.PostgresHba.Path,"Read");Exact("owned-file",Path.Combine(config.ExpectedPostgresDataDirectory,"ifm-owned-hba",t.NamespaceKey+".conf"),"Read","Write");
  Exact("owned-file",Path.Combine(worker.PreparedPlansDirectory,a.RunId.ToString("N")+"-"+a.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)+".json"),"Write");
  Exact("nats-config",Path.Combine(config.ReservationRoot,"nats-infrastructure",worker.InfrastructureInstance,"nats.conf"),"Write");Exact("nats-process",config.NatsExecutable.Path,"Provision");
  Exact("nats-auth","nats://127.0.0.1:14222/"+t.NatsAccount,"Connect");
  foreach(var db in new[]{"postgres",t.PostgresDatabase,t.RuntimePrincipal})Exact("postgres-admin","postgres://127.0.0.1:15432/"+db+"/"+administrator,"Read","Write","Connect");
  Exact("postgres-runtime","postgres://127.0.0.1:15432/"+t.PostgresDatabase+"/"+t.RuntimePrincipal,"Connect");Exact("postgres-runtime","postgres://127.0.0.1:15432/postgres/"+t.RuntimePrincipal,"Connect");
  foreach(var exe in new[]{config.PostgresDumpExecutable,config.PostgresRestoreExecutable})Exact("postgres-dump",exe.Path,"Read","Provision");
  if(snapshots.TryGetValue(a.RunId,out var snapshot))foreach(var artifact in snapshot.Package.Artifacts)Exact("accepted-content","sha256:"+artifact.Sha256+":"+artifact.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture),"Read");
  foreach(var selected in config.RetirementManifests.Where(x=>x.RunId==a.RunId&&x.Generation==a.Generation))Exact("owned-file",selected.Manifest.Path,"Read");
  if(retirements.TryGetValue((a.RunId,a.Generation),out var preservation))foreach(var pin in preservation.Originals)Exact("owned-file",pin.Path,"Read");
  return new(1,new(a.RunId,a.Generation,a.OwnerEpoch,a.SubmittedRequestSha256,a.ResolvedCaseSha256),rules.Distinct().ToArray(),4096,4096);
 }
 async Task<CaseResourceRetirementEvidence> PreserveAsync(ControlAttempt attempt,CaseResourcePlan plan,CancellationToken token)
 {
  var selected=config.RetirementManifests.SingleOrDefault(x=>x.RunId==attempt.RunId&&x.Generation==attempt.Generation)??throw new CaseControlException(503,"RESOURCE.RESET.ORIGINAL_PRESERVATION_REQUIRED","Backend-pinned original material role evidence is required before retirement; no summary is synthesized.");
  _=await ReadPinnedAsync(selected.Manifest,token);return new(selected.Manifest.Path,selected.Manifest.Sha256);
 }
 static async Task<byte[]> ReadPinnedAsync(ControlPinnedFile pin,CancellationToken token){WorkerBridgeFiles.RequireNoLinks(pin.Path);var bytes=await WorkerBridgeFiles.ReadAsync(pin.Path,token);if(WorkerBridgeFiles.Hash(bytes)!=pin.Sha256)throw new InvalidDataException("RESOURCE.HOST.PIN_CHANGED");return bytes;}
 static void RequirePrivate(string path){WorkerBridgeFiles.RequireNoLinks(path);if(OperatingSystem.IsWindows()){var allowed=new HashSet<string>([WindowsIdentity.GetCurrent().User!.Value,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null).Value]);foreach(FileSystemAccessRule rule in new FileInfo(path).GetAccessControl().GetAccessRules(true,true,typeof(SecurityIdentifier)))if(rule.AccessControlType==AccessControlType.Allow&&(rule.FileSystemRights&FileSystemRights.ReadData)!=0&&!allowed.Contains(rule.IdentityReference.Value))throw new UnauthorizedAccessException("RESOURCE.HOST.ADMIN_SECRET_NOT_PRIVATE");}else if((File.GetUnixFileMode(path)&(UnixFileMode.GroupRead|UnixFileMode.OtherRead|UnixFileMode.GroupWrite|UnixFileMode.OtherWrite))!=0)throw new UnauthorizedAccessException("RESOURCE.HOST.ADMIN_SECRET_NOT_PRIVATE");}
 void CleanupAccess(string capability,string destination,string mode)
 {
  var full=Path.GetFullPath(destination);WorkerBridgeFiles.RequireNoLinks(full);
  bool pinned=full.Equals(Path.GetFullPath(config.ConsoleSignalExecutable.Path),StringComparison.OrdinalIgnoreCase)||config.ConsoleSignalClosedDependencies.Any(p=>full.Equals(Path.GetFullPath(p.Path),StringComparison.OrdinalIgnoreCase));
  if(capability=="nats-process"&&(mode=="Read"&&pinned||mode=="Provision"&&full.Equals(Path.GetFullPath(config.ConsoleSignalExecutable.Path),StringComparison.OrdinalIgnoreCase)))return;
  var root=Path.Combine(config.ReservationRoot,"nats-infrastructure",worker.InfrastructureInstance);
  if(capability=="owned-file"&&mode=="Write"&&Path.GetDirectoryName(full)!.Equals(Path.GetFullPath(root),StringComparison.OrdinalIgnoreCase))
  {
   lock(infrastructure)foreach(var p in infrastructure)
   {
    if(!InfrastructureCleanupScope.IsJoinReceipt(root,full,p.Pid,p.StartedTicks))continue;
    // The backend verifies the retained physical process handle and joins it before this receipt write.
    // Requiring a live PID here would reject the successful shutdown we are preserving.
    return;
   }
  }
  throw new InvalidDataException("RESOURCE.HOST.UNDECLARED_INFRASTRUCTURE_CLEANUP");
 }
 public async ValueTask DisposeAsync(){try{StopResourceMonitors();await backend.DisposeAsync();foreach(var p in infrastructure)try{using var actual=Process.GetProcessById(p.Pid);if(!actual.HasExited&&actual.StartTime.ToUniversalTime().Ticks==p.StartedTicks)throw new InvalidOperationException("RESOURCE.HOST.INFRASTRUCTURE_NOT_JOINED");}catch(ArgumentException){}foreach(var s in sessions.Values)s.Seal();catalog.Dispose();}finally{combinedProcessScope.Dispose();}}
}
