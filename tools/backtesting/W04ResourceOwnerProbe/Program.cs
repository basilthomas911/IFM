using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;

if(args.Length!=2)throw new ArgumentException("<fresh private component owner.json> <new evidence.json>");
var ownerPath=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);
if(File.Exists(output))throw new IOException("New evidence output required");
var config=JsonNode.Parse(await File.ReadAllBytesAsync(ownerPath))!.AsObject();
if(config["Schema"]!.GetValue<string>()!="IFM.W04.PrivateComponentPostgres.v1"||config["OriginalClusterStarted"]!.GetValue<bool>())throw new InvalidDataException("Private fresh cluster proof required");
string Text(string name)=>config[name]!.GetValue<string>();
var root=Text("ComponentRoot");WorkerBridgeFiles.Owned(root,ownerPath);WorkerBridgeFiles.RequireNoLinks(root);
var runtime=Path.Combine(root,"runtime");var reservationsRoot=Path.Combine(root,"claims");
var statePath=Path.Combine(root,"probe-control-"+Path.GetFileNameWithoutExtension(output));if(Directory.Exists(statePath))throw new IOException("One-shot component control state required");
var h=new string('a',64);
var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="W04DisposableNewResourceComponentOnly_NotActualHistoricalInventory",coverage="Complete",exportRevision="NewComponentOnly",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
var store=VersionedControlStore.Open(statePath,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);
var profile=new CaseResourceEnvironmentProfile(2,Text("InfrastructureInstance"),runtime,reservationsRoot);
var authority=new CaseResourceAuthority(store,lease,profile);var reservations=new CaseResourceReservations(reservationsRoot,authority);
CaseResourcePlan? active=null;CaseAccessSession? access=null;var supervised=new List<Process>();var checks=new List<string>();var effectKind="Prepare";
var nats=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../.artifacts/blocker-resolution/tools/nats-2.11.0/nats-server-v2.11.0-windows-amd64/nats-server.exe"));
if(!File.Exists(nats))throw new IOException("Exact retained NATS binary required");
var adminSecret=await File.ReadAllTextAsync(Text("AdministratorSecretFile"));
var admin=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database="postgres",Username=Text("Administrator"),Password=adminSecret,Pooling=false};
var dump=Path.Combine(Path.GetDirectoryName(Text("ExecutablePath"))!,"pg_dump.exe");
var restore=Path.Combine(Path.GetDirectoryName(dump)!,"pg_restore.exe");
var helper=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../CaseResource.ConsoleSignal/bin/Debug/net11.0/CaseResource.ConsoleSignal.exe"));
if(!File.Exists(helper))throw new IOException("Closed console signal helper required");
var dependencies=new[]{".dll",".runtimeconfig.json",".deps.json"}.Select(suffix=>Path.ChangeExtension(helper,null)+suffix).Select(p=>new CaseResourceProcessPin(p,new FileInfo(p).Length,Hash(File.ReadAllBytes(p)))).ToArray();
var cleanupRules=new List<CaseAccessRule>();foreach(var path in dependencies.Select(p=>p.Path).Append(helper))cleanupRules.Add(new("nats-process","read",path));cleanupRules.Add(new("nats-process","provision",helper));cleanupRules.Add(new("owned-file","write",Path.Combine(reservationsRoot,"nats-infrastructure",profile.InfrastructureInstance),true));
var cleanup=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,lease.Epoch,h,h),cleanupRules.ToArray()),()=>{if(supervised.Count!=1)throw new InvalidDataException("Exact retained infrastructure process required");});
var options=new CaseResourceBackendOptions{PostgresAdministratorConnectionString=admin.ConnectionString,ExpectedPostgresSystemIdentifier=Text("PostgresSystemIdentifier"),PrivateInfrastructureRoot=root,ExpectedPostgresDataDirectory=Text("DataDirectory"),InfrastructureMarkerPath=Text("InfrastructureMarkerPath"),InfrastructureMarkerSha256=Text("InfrastructureMarkerSha256"),PostgresHbaFile=Text("PostgresHbaFile"),InitialPostgresHbaSha256=Text("PostgresHbaSha256"),PostgresDumpExecutable=dump,PostgresDumpExecutableSha256=Hash(await File.ReadAllBytesAsync(dump)),PostgresRestoreExecutable=restore,PostgresRestoreExecutableSha256=Hash(await File.ReadAllBytesAsync(restore)),ConsoleSignalExecutable=helper,ConsoleSignalExecutableSha256=Hash(await File.ReadAllBytesAsync(helper)),ConsoleSignalClosedDependencies=dependencies,AuthorizeInfrastructureCleanupAccess=(cap,dest,mode)=>cleanup.Require(cap,dest,mode),NatsExecutable=nats,NatsExecutableSha256=Hash(await File.ReadAllBytesAsync(nats)),SuperviseInfrastructureProcess=p=>supervised.Add(p),AuthorizeAccess=(cap,dest,mode)=>(access??throw new InvalidOperationException("Access subject missing")).Require(cap,dest,mode),PhysicalTimeout=TimeSpan.FromSeconds(30)};
await using var backend=new CaseOwnedResourceBackend(reservations,authority,options);
CaseResourcePlan Begin(long generation)
{
 effectKind="Prepare";
 var id=Guid.NewGuid();var effect=Guid.NewGuid();var current=new ControlAttempt(id,generation,Guid.NewGuid(),h,h,h,1,lease.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddMinutes(1),new());
 store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(new CaseControlState(LastGeneration:generation,Current:current,Effects:[new(effect,id,generation,lease.Epoch,"Prepare","Pending",DateTimeOffset.UtcNow)]),WorkerBridgeFiles.Json)!.AsObject());
 var plan=new CaseResourcePlan(2,new(id,generation,h,h,lease.Epoch),new(id,generation,h,profile.InfrastructureInstance,runtime,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-runtime","nats-runtime","component-only"),h);
 var t=plan.Validate();var rules=new List<CaseAccessRule>();
 foreach(var mode in new[]{"read","write","provision","retire","observe"})rules.Add(new("owned-file",mode,root,true));
 rules.Add(new("nats-config","write",Path.Combine(reservationsRoot,"nats-infrastructure",profile.InfrastructureInstance),true));
 rules.Add(new("nats-process","provision",nats));rules.Add(new("nats-process","read",nats));
 foreach(var destination in new[]{"postgres",t.PostgresDatabase,t.RuntimePrincipal})foreach(var mode in new[]{"read","write","connect"})rules.Add(new("postgres-admin",mode,$"postgres://127.0.0.1:15432/{destination}/{Text("Administrator")}"));
 foreach(var destination in new[]{"postgres",t.PostgresDatabase})foreach(var mode in new[]{"read","connect"})rules.Add(new("postgres-runtime",mode,$"postgres://127.0.0.1:15432/{destination}/{t.RuntimePrincipal}"));
 foreach(var mode in new[]{"connect","publish","subscribe"})rules.Add(new("nats-control",mode,$"nats://127.0.0.1:14222/IFM_SYS_{profile.InfrastructureInstance}"));
 foreach(var path in new[]{dump,restore})foreach(var mode in new[]{"read","provision"})rules.Add(new("postgres-dump",mode,path));
 rules.Add(new("nats-auth","connect",$"nats://127.0.0.1:14222/{t.NatsAccount}"));
 active=plan;access=new(new(1,new(id,generation,lease.Epoch,h,h),rules.ToArray()),()=>new ControllerEffectFence(store,lease).Require(active!.Attempt,effectKind));return plan;
}
async Task<CaseResourceBackendObservation> Retire(CaseResourcePlan plan)
{
 var state=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)!;var op=Guid.NewGuid();
 var effects=(state.Effects??[]).Select(e=>e with{Status="Complete",FinishedAtUtc=DateTimeOffset.UtcNow}).Append(new ControlEffectWitness(Guid.NewGuid(),plan.Attempt.RunId,plan.Attempt.Generation,lease.Epoch,"ResetFresh","Pending",DateTimeOffset.UtcNow)).ToArray();
 var retiredState=state with{Current=state.Current! with{Phase=ControlPhase.Terminal,Worker=ControlWorkerState.NotCreated,Reconciliation=ControlReconciliation.NotRequired,Evidence=ControlEvidenceState.Complete,AdmissionClosed=true},ActiveReset=new(plan.Attempt.RunId,plan.Attempt.Generation,lease.Epoch,op),Effects=effects};
 store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(retiredState,WorkerBridgeFiles.Json)!.AsObject());
 effectKind="ResetFresh";active=plan with{Attempt=plan.Attempt with{EffectOperationId=op}};
 var directory=Path.Combine(runtime,"preserved",plan.Attempt.RunId.ToString("N"));CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);
 var original=Path.Combine(directory,"actual-control-no-business-admission.json");await WorkerBridgeFiles.WriteImmutableAsync(original,store.Read().State,default);
 var pin=new CaseResourceOriginalPin("NoBusinessAdmission",original,new FileInfo(original).Length,Hash(await File.ReadAllBytesAsync(original)));
 var manifest=new CaseResourcePreservationManifest(2,plan.Attempt.RunId,plan.Attempt.Generation,h,h,true,false,false,[],[pin],true);
 var path=Path.Combine(directory,"preservation-manifest.json");await WorkerBridgeFiles.WriteImmutableAsync(path,manifest,default);
 var witness=new CaseResourceRetirementEvidence(path,Hash(await File.ReadAllBytesAsync(path)));
 var result=await backend.RetireAsync(active,witness);checks.Add("ActualDatabaseArchiveDecodeAndAuthorityRetired");
 var again=await backend.RetireAsync(active,witness);if(JsonSerializer.Serialize(again)!=JsonSerializer.Serialize(result))throw new InvalidDataException("Retirement retry changed original receipt");checks.Add("ExactRetirementIntentIdempotent");
 await using var db=new NpgsqlConnection(admin.ConnectionString);await db.OpenAsync();await using var command=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_database WHERE datname=@db),EXISTS(SELECT 1 FROM pg_roles WHERE rolname=@role)",db);command.Parameters.AddWithValue("db",plan.Validate().PostgresDatabase);command.Parameters.AddWithValue("role",plan.Validate().RuntimePrincipal);await using var reader=await command.ExecuteReaderAsync();if(!await reader.ReadAsync()||reader.GetBoolean(0)||reader.GetBoolean(1))throw new InvalidDataException("Retired database/principal remains");checks.Add("IndependentDatabasePrincipalAbsenceReadback");return result;
}
try
{
 var plan=Begin(1);var receipt=await backend.PrepareAsync(plan);checks.Add("ActualPGAndAuthenticatedNatsProvisioned");
 var same=await backend.PrepareAsync(plan);if(JsonSerializer.Serialize(same)!=JsonSerializer.Serialize(receipt))throw new InvalidDataException("Prepare retry changed original receipt");checks.Add("ExactIntentRetryReturnsOriginalReceipt");
 _=await backend.AuthenticateAsync(plan);checks.Add("ActualResourceReadbackAuthenticated");
 var handles=JsonNode.Parse(await File.ReadAllBytesAsync(receipt.RuntimeSecretFile))!;var password=await File.ReadAllTextAsync(handles["Postgres"]!.GetValue<string>());
 var client=new NpgsqlConnectionStringBuilder(admin.ConnectionString){Database=receipt.PostgresDatabase,Username=receipt.RuntimePrincipal,Password=password};
 await using(var db=new NpgsqlConnection(client.ConnectionString)){await db.OpenAsync();await using var query=new NpgsqlCommand("SELECT current_database(),current_user,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication FROM pg_roles r WHERE r.rolname=current_user",db);await using var reader=await query.ExecuteReaderAsync();if(!await reader.ReadAsync()||reader.GetString(0)!=receipt.PostgresDatabase||reader.GetString(1)!=receipt.RuntimePrincipal||Enumerable.Range(2,4).Any(reader.GetBoolean))throw new InvalidDataException("Runtime authority widened");}checks.Add("ActualRuntimePrincipalRestricted");
 client.Database="postgres";try{await using var foreign=new NpgsqlConnection(client.ConnectionString);await foreign.OpenAsync();throw new InvalidDataException("Foreign database access permitted");}catch(PostgresException e)when(e.SqlState=="28000"){checks.Add("ActualForeignDatabaseConnectionRejected");}
 var snapshot=access!.Snapshot();if(snapshot.CompleteNormalEffectCoverage)throw new InvalidDataException("Component cannot prove normal effect coverage");
 var retired=await Retire(plan);var second=Begin(2);var secondReceipt=await backend.PrepareAsync(second);
 if(secondReceipt.PostgresDatabase==receipt.PostgresDatabase||secondReceipt.RuntimePrincipal==receipt.RuntimePrincipal||secondReceipt.NatsAccount==receipt.NatsAccount||secondReceipt.Claim.MutableDirectory==receipt.Claim.MutableDirectory||secondReceipt.NatsProcessIdentity.ProcessId!=receipt.NatsProcessIdentity.ProcessId)throw new InvalidDataException("Fresh namespace/service identity contract failed");checks.Add("SecondFreshNamespaceOnExactOwnedInfrastructure");
 var secondRetired=await Retire(second);await backend.DisposeAsync();if(supervised.Count!=1)throw new InvalidDataException("Unexpected infrastructure roster");try{using var live=Process.GetProcessById(receipt.NatsProcessIdentity.ProcessId);if(live.StartTime.ToUniversalTime().Ticks==receipt.NatsProcessIdentity.StartedUtcTicks)throw new InvalidDataException("Infrastructure process not joined");}catch(ArgumentException){}
 var joins=Directory.GetFiles(Path.Combine(reservationsRoot,"nats-infrastructure",profile.InfrastructureInstance),"console-join-*.json");if(joins.Length!=1)throw new InvalidDataException("Exact graceful join receipt required");var joined=JsonNode.Parse(await File.ReadAllBytesAsync(joins[0]))!;if(joined["NatsProcessId"]!.GetValue<int>()!=receipt.NatsProcessIdentity.ProcessId||!joined["Graceful"]!.GetValue<bool>()||joined["Forced"]!.GetValue<bool>())throw new InvalidDataException("Graceful join not authenticated");checks.Add("OwnedWindowsNatsGracefullyJoined");
 await Write(new{Status="Passed",Scope="ActualDisposablePGNatsResourceComponentOnly",Checks=checks,ResourceReceipt=receipt,SecondResourceReceipt=secondReceipt,Retirement=retired,SecondRetirement=secondRetired,Access=snapshot,CleanupAccess=cleanup.Snapshot(),NormalApplicationStarted=false,FinancialLifecycleExecuted=false,FinancialStateSeeded=false,OriginalClusterStarted=false});
}
catch(Exception error){await Write(new{Status="Failed",Scope="ActualDisposablePGNatsResourceComponentOnly",Checks=checks,Access=access?.Snapshot(),Code=error is CaseAccessException a?a.Code:error.GetType().Name,Detail=error is CaseAccessException?error.Message:error is PostgresException p?p.SqlState:error.Message.StartsWith("RESOURCE.")?error.Message:"Private component failure; no raw exception retained",NormalApplicationStarted=false,FinancialLifecycleExecuted=false,OriginalClusterStarted=false});return 2;}
return 0;
async Task Write(object value){Directory.CreateDirectory(Path.GetDirectoryName(output)!);await using var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);await JsonSerializer.SerializeAsync(file,value,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);Console.WriteLine(JsonSerializer.Serialize(new{Evidence=output,ChecksPassed=checks.Count,NormalApplicationStarted=false,FinancialLifecycleExecuted=false}));}
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
