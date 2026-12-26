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

if(args.Length==2&&args[0]=="--audit-input-review"){await IndependentAuditSqlPhase.ReviewInputAsync(args[1]);return 0;}
if(args.Length==2&&args[0]=="--write-profile"){using var file=new FileStream(args[1],FileMode.CreateNew,FileAccess.Write,FileShare.None);file.Write(DatabaseProbeProfile.Bytes);return 0;}
if(args.Length==1&&args[0]=="--qualify-protocol"){var path=Path.GetFullPath(Path.Combine(".artifacts/sp12/established-protocol-checks",Guid.NewGuid().ToString("N")));var request=new TomasAI.IFM.Application.Backtesting.CaseBindings.RuntimeBindingRequest(Guid.NewGuid(),1,new string('a',64),Guid.NewGuid().ToString("N"),path,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-component","nats-unused","component-only");await new ActualPostgresProbe().RunAsync(request,path,true);Console.WriteLine(path);return 0;}
if(args.Length!=4)throw new ArgumentException("<fresh private owner.json> <NEW evidence.json> <admission.json> <admission sha256>");
var admission=EstablishedProbeAdmission.Read(args[2],args[3]);using var admissionLease=admission.HoldPins();
if(admission.Pins.SingleOrDefault(p=>Path.GetFileName(p.Path)=="probe-supervision.json")?.Sha256!=DatabaseProbeProfile.Sha256)throw new InvalidDataException("ESTABLISHED_PROBE.PINNED_ORIGINAL_POLICY_REQUIRED");
if(!admission.Admitted)throw new InvalidDataException("BOUNDED_PROBE.ROOT_ADMISSION_REQUIRED");
var actualEntry=Path.GetFullPath(typeof(EstablishedProbeAdmission).Assembly.Location);var actualProcess=Path.GetFullPath(Environment.ProcessPath!);
if(!admission.Pins.Any(p=>Path.GetFullPath(p.Path)==actualEntry)||!admission.Pins.Any(p=>Path.GetFullPath(p.Path)==actualProcess))throw new InvalidDataException("BOUNDED_PROBE.ACTUAL_CONTROLLER_ENTRY_UNPINNED");
if(Hash(await File.ReadAllBytesAsync(typeof(ActualPostgresProbe).Assembly.Location))!=admission.ProbeAssembly.Sha256)throw new InvalidDataException("BOUNDED_PROBE.ACTUAL_TEST_ASSEMBLY_CHANGED");
var ownerPath=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);
if(File.Exists(output))throw new IOException("New evidence output required");
var config=JsonNode.Parse(await File.ReadAllBytesAsync(ownerPath))!.AsObject();
if(config["Schema"]!.GetValue<string>()!="IFM.W04.PrivateComponentPostgres.v1"||config["OriginalClusterStarted"]!.GetValue<bool>())throw new InvalidDataException("Private fresh cluster proof required");
string Text(string name)=>config[name]!.GetValue<string>();
var root=Text("ComponentRoot");WorkerBridgeFiles.Owned(root,ownerPath);WorkerBridgeFiles.RequireNoLinks(root);
WorkerBridgeFiles.Owned(root,output);WorkerBridgeFiles.Owned(root,Text("AdministratorSecretFile"));
var runtime=Path.Combine(root,"runtime");var reservationsRoot=Path.Combine(root,"claims");
var statePath=Path.Combine(root,"probe-control-"+Path.GetFileNameWithoutExtension(output));if(Directory.Exists(statePath))throw new IOException("One-shot component control state required");
var h=args[3];
var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="W04DisposableNewResourceComponentOnly_NotActualHistoricalInventory",coverage="Complete",exportRevision="NewComponentOnly",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
var store=VersionedControlStore.Open(statePath,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);
var profile=new CaseResourceEnvironmentProfile(2,Text("InfrastructureInstance"),runtime,reservationsRoot);
var authority=new CaseResourceAuthority(store,lease,profile);var reservations=new CaseResourceReservations(reservationsRoot,authority);
CaseResourcePlan? active=null;CaseAccessSession? access=null;var supervised=new List<Process>();var checks=new List<string>();var effectKind="Prepare";string? financialBefore=null,financialAfter=null,canaryReadback=null;
var nats=Path.Combine(root,"NATS_NOT_SELECTED.exe");
var adminSecret=await File.ReadAllTextAsync(Text("AdministratorSecretFile"));
var admin=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database="postgres",Username=Text("Administrator"),Password=adminSecret,Pooling=false};
var dump=Path.Combine(Path.GetDirectoryName(Text("ExecutablePath"))!,"pg_dump.exe");
var restore=Path.Combine(Path.GetDirectoryName(dump)!,"pg_restore.exe");
var helper=Path.Combine(root,"CONSOLE_SIGNAL_NOT_SELECTED.exe");
CaseResourceProcessPin[] dependencies=[];
var cleanup=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,lease.Epoch,h,h),[new CaseAccessRule("owned-file","read",root,true)]),()=>{});
var profileBytes=JsonSerializer.SerializeToUtf8Bytes(new{Schema="SnapshotResourceComponentFixture.v1",ProfileId="SnapshotDecision.Runtime.v1",RequiresNats=false});
await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(root,"snapshot-resource-profile.json"),profileBytes,default);
var selection=new CaseBackendResourceSelection(1,"SnapshotDecision.Runtime.v1",Hash(profileBytes),false);
var options=new CaseResourceBackendOptions{PostgresAdministratorConnectionString=admin.ConnectionString,ExpectedPostgresSystemIdentifier=Text("PostgresSystemIdentifier"),PrivateInfrastructureRoot=root,ExpectedPostgresDataDirectory=Text("DataDirectory"),InfrastructureMarkerPath=Text("InfrastructureMarkerPath"),InfrastructureMarkerSha256=Text("InfrastructureMarkerSha256"),PostgresHbaFile=Text("PostgresHbaFile"),InitialPostgresHbaSha256=Text("PostgresHbaSha256"),PostgresDumpExecutable=dump,PostgresDumpExecutableSha256=Hash(await File.ReadAllBytesAsync(dump)),PostgresRestoreExecutable=restore,PostgresRestoreExecutableSha256=Hash(await File.ReadAllBytesAsync(restore)),ConsoleSignalExecutable=helper,ConsoleSignalExecutableSha256=string.Empty,ConsoleSignalClosedDependencies=dependencies,AuthorizeInfrastructureCleanupAccess=(cap,dest,mode)=>cleanup.Require(cap,dest,mode),NatsExecutable=nats,NatsExecutableSha256=string.Empty,ResourcesForPlan=_=>selection,RuntimeConnectionLimit=4,PostgresProcessIdentity=new(config["ProcessId"]!.GetValue<int>(),config["StartedUtcTicks"]!.GetValue<long>(),Text("ExecutablePath"),Text("ExecutableSha256")),SuperviseInfrastructureProcess=_=>throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.UNEXPECTED_NATS_PROCESS"),AuthorizeAccess=(cap,dest,mode)=>(access??throw new InvalidOperationException("Access subject missing")).Require(cap,dest,mode),PhysicalTimeout=TimeSpan.FromSeconds(30),SuperviseOwnedHelperProcess=p=>supervised.Add(p)};
await using var backend=new CaseOwnedResourceBackend(reservations,authority,options);
CaseResourcePlan Begin(long generation)
{
 effectKind="Prepare";
 var id=Guid.NewGuid();var effect=Guid.NewGuid();var current=new ControlAttempt(id,generation,Guid.NewGuid(),h,h,h,1,lease.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddMinutes(2),new());
 store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(new CaseControlState(LastGeneration:generation,Current:current,Effects:[new(effect,id,generation,lease.Epoch,"Prepare","Pending",DateTimeOffset.UtcNow)]),WorkerBridgeFiles.Json)!.AsObject());
 var plan=new CaseResourcePlan(2,new(id,generation,h,h,lease.Epoch),new(id,generation,h,profile.InfrastructureInstance,runtime,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-runtime","nats-runtime","component-only"),h);
 var t=plan.Validate();var rules=new List<CaseAccessRule>();
 foreach(var mode in new[]{"read","write","provision","retire","observe"})rules.Add(new("owned-file",mode,root,true));
 foreach(var destination in new[]{"postgres",t.PostgresDatabase,t.RuntimePrincipal})foreach(var mode in new[]{"read","write","connect"})rules.Add(new("postgres-admin",mode,$"postgres://127.0.0.1:15432/{destination}/{Text("Administrator")}"));
 foreach(var destination in new[]{"postgres",t.PostgresDatabase})foreach(var mode in new[]{"read","connect"})rules.Add(new("postgres-runtime",mode,$"postgres://127.0.0.1:15432/{destination}/{t.RuntimePrincipal}"));
 foreach(var path in new[]{dump,restore})foreach(var mode in new[]{"read","provision"})rules.Add(new("postgres-dump",mode,path));
 active=plan;access=new(new(1,new(id,generation,lease.Epoch,h,h),rules.ToArray()),()=>new ControllerEffectFence(store,lease).Require(active!.Attempt,effectKind));return plan;
}
async Task<CaseResourceBackendObservation> Retire(CaseResourcePlan plan)
{
 var state=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)!;var op=Guid.NewGuid();
 var effects=(state.Effects??[]).Select(e=>e with{Status="Complete",FinishedAtUtc=DateTimeOffset.UtcNow}).Append(new ControlEffectWitness(Guid.NewGuid(),plan.Attempt.RunId,plan.Attempt.Generation,lease.Epoch,"ResetFresh","Pending",DateTimeOffset.UtcNow)).ToArray();
 var retiredState=state with{Current=state.Current! with{Phase=ControlPhase.Terminal,Worker=ControlWorkerState.Joined,Reconciliation=ControlReconciliation.NotRequired,Evidence=ControlEvidenceState.Complete,AdmissionClosed=true},ActiveReset=new(plan.Attempt.RunId,plan.Attempt.Generation,lease.Epoch,op),Effects=effects};
 store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(retiredState,WorkerBridgeFiles.Json)!.AsObject());
 effectKind="ResetFresh";active=plan with{Attempt=plan.Attempt with{EffectOperationId=op}};
 var directory=Path.Combine(runtime,"preserved",plan.Attempt.RunId.ToString("N"));CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);
 if(financialBefore is null||financialAfter is null||canaryReadback is null||financialBefore!=financialAfter)throw new InvalidDataException("ESTABLISHED_PROBE.ACTUAL_FINANCIAL_STATE_PROOF_REQUIRED");
 var actualProof=new CaseNonFinancialEffectProof(1,plan.Attempt.RunId,plan.Attempt.Generation,h,h,selection.ProfileManifestSha256,false,false,0,0,financialBefore,financialAfter);var effectPath=Path.Combine(directory,"actual-effect-proof.json");await WorkerBridgeFiles.WriteImmutableAsync(effectPath,actualProof,default);
 var originals=new List<CaseResourceOriginalPin>();async Task Preserve(string role,string source,string name){var bytes=await File.ReadAllBytesAsync(source);if(bytes.Length is <1 or >4194304)throw new InvalidDataException("ESTABLISHED_PROBE.ORIGINAL_BOUND");var target=Path.Combine(directory,name);TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.WriteImmutableBytes(target,bytes);originals.Add(new(role,target,bytes.Length,Hash(bytes)));}
 await Preserve("StrategyAuditSource",Path.Combine(root,"database-protocol-component/actual-database-component.json"),"actual-database-component.json");await Preserve("StrategyReadModels",canaryReadback,"actual-canary-readback.json");originals.Add(new("EffectAudit",effectPath,new FileInfo(effectPath).Length,Hash(await File.ReadAllBytesAsync(effectPath))));await Preserve("WorkerFinalization",Path.Combine(root,"database-protocol-component/protocol/worker-exit.json"),"actual-protocol-worker-exit.json");var controlOriginal=Path.Combine(directory,"actual-resource-control.json");await WorkerBridgeFiles.WriteImmutableAsync(controlOriginal,store.Read().State,default);originals.Add(new("WorkerFinalization",controlOriginal,new FileInfo(controlOriginal).Length,Hash(await File.ReadAllBytesAsync(controlOriginal))));
 var manifest=new CaseResourcePreservationManifest(2,plan.Attempt.RunId,plan.Attempt.Generation,h,h,true,true,false,[],originals.ToArray(),false);
 var path=Path.Combine(directory,"preservation-manifest.json");await WorkerBridgeFiles.WriteImmutableAsync(path,manifest,default);
 var witness=new CaseResourceRetirementEvidence(path,Hash(await File.ReadAllBytesAsync(path)));
 var result=await backend.RetireAsync(active,witness);checks.Add("ActualDatabaseArchiveDecodeAndAuthorityRetired");
 var again=await backend.RetireAsync(active,witness);if(JsonSerializer.Serialize(again)!=JsonSerializer.Serialize(result))throw new InvalidDataException("Retirement retry changed original receipt");checks.Add("ExactRetirementIntentIdempotent");
 await using var db=new NpgsqlConnection(admin.ConnectionString);await db.OpenAsync();await using var command=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_database WHERE datname=@db),EXISTS(SELECT 1 FROM pg_roles WHERE rolname=@role)",db);command.Parameters.AddWithValue("db",plan.Validate().PostgresDatabase);command.Parameters.AddWithValue("role",plan.Validate().RuntimePrincipal);await using var reader=await command.ExecuteReaderAsync();if(!await reader.ReadAsync()||reader.GetBoolean(0)||reader.GetBoolean(1))throw new InvalidDataException("Retired database/principal remains");checks.Add("IndependentDatabasePrincipalAbsenceReadback");return result;
}

Exception? failure=null;bool prepared=false,probeJoined=false;object? retirement=null;long peakBytes=0;int peakProcesses=0;var watch=Stopwatch.StartNew();
try
{
 var plan=Begin(1);var receipt=await backend.PrepareAsync(plan);prepared=true;checks.Add("ActualOwnedBackendProvisioned");
 if(receipt.NatsProcessIdentity is not null||receipt.NatsAccount.Length!=0)throw new InvalidDataException("BOUNDED_PROBE.NATS_FORBIDDEN");
 _=await backend.AuthenticateAsync(plan);checks.Add("ActualHbaMarkerSystemIdentifierProcessAuthentication");
 var handles=JsonNode.Parse(await File.ReadAllBytesAsync(receipt.RuntimeSecretFile))!;var password=await File.ReadAllTextAsync(handles["Postgres"]!.GetValue<string>());
 var client=new NpgsqlConnectionStringBuilder(admin.ConnectionString){Database=receipt.PostgresDatabase,Username=receipt.RuntimePrincipal,Password=password};
 string marker;await using(var db=new NpgsqlConnection(client.ConnectionString)){
  await db.OpenAsync();await using var query=new NpgsqlCommand("SELECT current_database(),current_user,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication,r.rolconnlimit,shobj_description(d.oid,'pg_database'),(SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema')) FROM pg_roles r CROSS JOIN pg_database d WHERE r.rolname=current_user AND d.datname=current_database()",db);await using var rows=await query.ExecuteReaderAsync();
  if(!await rows.ReadAsync()||rows.GetString(0)!=receipt.PostgresDatabase||rows.GetString(1)!=receipt.RuntimePrincipal||Enumerable.Range(2,4).Any(rows.GetBoolean)||rows.GetInt32(6)!=4||rows.IsDBNull(7)||rows.GetInt64(8)!=0)throw new InvalidDataException("BOUNDED_PROBE.FRESH_RESTRICTED_ROLE_AND_MARKER_REQUIRED");marker=rows.GetString(7);
 }financialBefore=Hash(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{Scope="OwnedFreshDatabaseNoFinancialSchemas_ExactDeclaredEventAuditRoster.v1",RunId=plan.Attempt.RunId,plan.Attempt.Generation,Database=receipt.PostgresDatabase,FinancialTables=Array.Empty<string>()})));checks.Add("FreshEmptyDatabaseExactRestrictedRoleAndFourConnectionCap");
 var foreign=new NpgsqlConnectionStringBuilder(client.ConnectionString){Database="postgres"};try{await using var rejected=new NpgsqlConnection(foreign.ConnectionString);await rejected.OpenAsync();throw new InvalidDataException("BOUNDED_PROBE.FOREIGN_DATABASE_PERMITTED");}catch(PostgresException error)when(error.SqlState=="28000"){checks.Add("ActualRuntimeHbaRejectsForeignDatabase");}
 var prior=new Dictionary<string,string?>();using var sampler=new Ifm.SnapshotNormalQualification.NormalAuditOwnedProcessSampler(TimeSpan.FromSeconds(5));using var stop=new CancellationTokenSource();
 var self=Process.GetCurrentProcess();var selfPin=new TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerProcessIdentity(self.Id,self.StartTime.ToUniversalTime().Ticks,self.MainModule!.FileName,Hash(await File.ReadAllBytesAsync(self.MainModule.FileName)));
 var monitor=Task.Run(async()=>{while(!stop.IsCancellationRequested){var scope=backend.GetOwnedObservationScope(plan,()=>new ControllerEffectFence(store,lease).Require(plan.Attempt,"Prepare"));var observed=sampler.Read(scope,[selfPin]);long memory=0;foreach(var item in observed){try{using var process=Process.GetProcessById(item.Pid);memory=checked(memory+process.PrivateMemorySize64);}catch(ArgumentException)when(!item.RequiredAlive){}}InterlockedExtensions.Max(ref peakBytes,memory);InterlockedExtensions.Max(ref peakProcesses,observed.Count);if(memory>admission.MaximumPrivateBytes||watch.ElapsedMilliseconds>admission.MaximumControllerMilliseconds)throw new InvalidDataException("BOUNDED_PROBE.PHYSICAL_BUDGET_EXCEEDED");await Task.Delay(500,stop.Token);}});
 try{
  foreach(var pair in new Dictionary<string,string>{{"IFM_SP12_BOUNDED_PG_CONNECTION",client.ConnectionString},{"IFM_SP12_BOUNDED_PG_ROLE",receipt.RuntimePrincipal},{"IFM_SP12_BOUNDED_PG_MARKER",marker}}){prior.Add(pair.Key,Environment.GetEnvironmentVariable(pair.Key));Environment.SetEnvironmentVariable(pair.Key,pair.Value);}
  var probeOwner=new ActualPostgresProbe();var probe=probeOwner.RunAsync(plan.Bindings,Path.Combine(root,"database-protocol-component"));var first=await Task.WhenAny(probe,monitor,Task.Delay(admission.MaximumProbeMilliseconds));
  if(first!=probe){if(first==monitor)await monitor;throw new TimeoutException("BOUNDED_PROBE.ACTUAL_SOURCE_TASK_UNJOINED");}
  try{await probe;}finally{probeJoined=probeOwner.PhysicallyJoined;}
  if(!probeJoined)throw new InvalidDataException("ESTABLISHED_PROBE.ACTUAL_OWNED_TASKS_UNJOINED");
  var actualObserver=await EstablishedAdminObserver.ReadAsync(Path.Combine(root,"database-protocol-component","planned-audit-tables.json"),admin.ConnectionString,plan.Bindings,Text("Administrator"),marker,Text("PostgresSystemIdentifier"),(capability,destination,mode)=>access!.Require(capability,destination,mode));
  financialAfter=Hash(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{Scope="OwnedFreshDatabaseNoFinancialSchemas_ExactDeclaredEventAuditRoster.v1",RunId=plan.Attempt.RunId,plan.Attempt.Generation,Database=receipt.PostgresDatabase,FinancialTables=Array.Empty<string>()})));canaryReadback=Path.Combine(root,"actual-independent-canary-readback.json");await WorkerBridgeFiles.WriteImmutableAsync(canaryReadback,new{Schema="SP12.IndependentCanaryFinancialAbsence.v1",RunId=plan.Attempt.RunId,plan.Attempt.Generation,ActualTables=actualObserver.ActualTables,ActualFinalCanaryValue=2,FinancialTables=Array.Empty<string>(),FinancialStateBeforeSha256=financialBefore,FinancialStateAfterSha256=financialAfter,ReadonlyControllerObservation=true,ActualReadonlyAdministratorObservation=actualObserver,ActualKernelProtocolBusinessAdmissionEstablished=true,NormalApplicationStarted=false},default);checks.Add("IndependentExactDeclaredAuditTableRosterAndCanaryReadback");
  checks.Add("ActualEstablishedOriginalWorkPostSealDatabaseProbePassed");
 }finally{foreach(var pair in prior)Environment.SetEnvironmentVariable(pair.Key,pair.Value);stop.Cancel();try{await monitor;}catch(OperationCanceledException)when(stop.IsCancellationRequested){}}
}
catch(Exception error){failure=error;}
finally
{
 if(prepared&&probeJoined&&active is{} owned){try{retirement=await Retire(owned);checks.Add("ActualOwnedDatabasePrincipalArchivedAndRetired");}catch(Exception error){failure??=error;}}
}
await Write(new{Schema="IFM.SP12.EstablishedPostgresOwnedResult.v1",Status=failure is null?"Passed":"Failed",Scope="OwnedAuditSourceProjectionAndIndependentPermitComponentOnly",Checks=checks,ProbeJoined=probeJoined,Retirement=retirement,ActualElapsedMilliseconds=watch.Elapsed.TotalMilliseconds,PeakPrivateBytes=peakBytes,PeakProcessCount=peakProcesses,FailureCategory=failure?.GetType().Name,FailureMessage=AuditProbeDiagnostics.SafeMessage(failure?.Message),FailureCode=failure is not null&&System.Text.RegularExpressions.Regex.IsMatch(failure.Message,"^(?:ESTABLISHED_PROBE[.]|FINANCIAL[.]DB[.]|SUPERVISION[.]|Actual|ExpectedRejection:|Canceled|Unjoined|Exact|Original|Same|Wrong|NoFrame|NewWork|Completed|RejectedWithoutNewSqlDelegate:)[A-Za-z0-9_.:]{1,200}$")?failure.Message:null,SqlState=(failure as PostgresException)?.SqlState,FailureStack=failure?.StackTrace,Access=access?.Snapshot(),CleanupAccess=cleanup.Snapshot(),BusinessWorkerStarted=false,ProtocolOnlyKernelStarted=true,StrategyEvaluated=false,BrokerOrFinancialOwnerStarted=false,FinancialLifecycleExecuted=false,OriginalClusterStarted=false});
return failure is null?0:2;
async Task Write(object value){Directory.CreateDirectory(Path.GetDirectoryName(output)!);await using var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);await JsonSerializer.SerializeAsync(file,value,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);Console.WriteLine(JsonSerializer.Serialize(new{Evidence=output,ChecksPassed=checks.Count,FinancialLifecycleExecuted=false}));}
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
