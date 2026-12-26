using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Ifm.SnapshotNativeJournalOwner;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNativeMappingProbe;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;

if(args.Length!=4)throw new ArgumentException("<fresh private owner.json> <NEW evidence.json> <admission.json> <admission sha256>");
var admission=NativeJournalProbeAdmission.Read(args[2],args[3]);using var admissionLease=admission.HoldPins();
if(!admission.Admitted)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.ROOT_ADMISSION_REQUIRED");
var actualEntry=Path.GetFullPath(typeof(NativeJournalProbeAdmission).Assembly.Location);var actualProcess=Path.GetFullPath(Environment.ProcessPath!);
if(!admission.Pins.Any(p=>Path.GetFullPath(p.Path)==actualEntry)||!admission.Pins.Any(p=>Path.GetFullPath(p.Path)==actualProcess))throw new InvalidDataException("NATIVE_JOURNAL_PROBE.ACTUAL_CONTROLLER_ENTRY_UNPINNED");
if(Hash(await File.ReadAllBytesAsync(typeof(OwnedNativeJournalSourceSession).Assembly.Location))!=admission.ProbeAssembly.Sha256)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.ACTUAL_TEST_ASSEMBLY_CHANGED");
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
var originalTemplate=JsonSerializer.Deserialize<NativeMappingInvocation>(File.ReadAllBytes(admission.NativeInvocation.Path))??throw new InvalidDataException("JOURNAL.ORIGINAL_BUDGET_PROFILE_REQUIRED");
using var originalBudgets=new SnapshotControlSupervision(Path.Combine(root,"source-control"),[new(h,originalTemplate.PhysicalProfile)],originalTemplate.PhysicalProfile,()=>store.RequireCurrent(lease));
var profile=new CaseResourceEnvironmentProfile(2,Text("InfrastructureInstance"),runtime,reservationsRoot);
var authority=new CaseResourceAuthority(store,lease,profile);var reservations=new CaseResourceReservations(reservationsRoot,authority);
CaseResourcePlan? active=null;CaseAccessSession? access=null;var supervised=new List<Process>();var checks=new List<string>();var effectKind="Prepare";
bool sourceWholeOwnerJoined=false;object? controllerObservationEvidence=null;NativeJournalOperationResult? actualSourceResult=null;var nativeProcessPins=new List<WorkerProcessIdentity>();
#if CALLER_CANCELLATION_PROBE
Ifm.SnapshotNativeJournalCallerCancellation.NativeJournalCallerCancellationReceipt? callerCancellationReceipt=null;
bool callerCancellationQualified=false;
string? callerCancellationWatcherFailure=null;
#endif
var nats=admission.NatsExecutable.Path;
var adminSecret=await File.ReadAllTextAsync(Text("AdministratorSecretFile"));
var admin=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database="postgres",Username=Text("Administrator"),Password=adminSecret,Pooling=false};
var dump=Path.Combine(Path.GetDirectoryName(Text("ExecutablePath"))!,"pg_dump.exe");
var restore=Path.Combine(Path.GetDirectoryName(dump)!,"pg_restore.exe");
var helper=admission.ConsoleSignal.Path;
CaseResourceProcessPin[] dependencies=admission.ConsoleDependencies.Select(p=>new CaseResourceProcessPin(p.Path,p.Length,p.Sha256)).ToArray();
var cleanup=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,lease.Epoch,h,h),[new CaseAccessRule("owned-file","read",root,true),new("owned-file","write",root,true),new("nats-process","read",helper),new("nats-process","provision",helper),..dependencies.Select(p=>new CaseAccessRule("nats-process","read",p.Path))]),()=>{});
var profileBytes=JsonSerializer.SerializeToUtf8Bytes(new{Schema="SnapshotResourceComponentFixture.v1",ProfileId="FeedIntegration.Runtime.v1",RequiresNats=true});
await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(root,"snapshot-resource-profile.json"),profileBytes,default);
var selection=new CaseBackendResourceSelection(1,"FeedIntegration.Runtime.v1",Hash(profileBytes),true);
var options=new CaseResourceBackendOptions{PostgresAdministratorConnectionString=admin.ConnectionString,ExpectedPostgresSystemIdentifier=Text("PostgresSystemIdentifier"),PrivateInfrastructureRoot=root,ExpectedPostgresDataDirectory=Text("DataDirectory"),InfrastructureMarkerPath=Text("InfrastructureMarkerPath"),InfrastructureMarkerSha256=Text("InfrastructureMarkerSha256"),PostgresHbaFile=Text("PostgresHbaFile"),InitialPostgresHbaSha256=Text("PostgresHbaSha256"),PostgresDumpExecutable=dump,PostgresDumpExecutableSha256=Hash(await File.ReadAllBytesAsync(dump)),PostgresRestoreExecutable=restore,PostgresRestoreExecutableSha256=Hash(await File.ReadAllBytesAsync(restore)),ConsoleSignalExecutable=helper,ConsoleSignalExecutableSha256=admission.ConsoleSignal.Sha256,ConsoleSignalClosedDependencies=dependencies,AuthorizeInfrastructureCleanupAccess=(cap,dest,mode)=>cleanup.Require(cap,dest,mode),NatsExecutable=nats,NatsExecutableSha256=admission.NatsExecutable.Sha256,ResourcesForPlan=_=>selection,RemainingMandatoryOriginalBytesForPlan=p=>File.Exists(Path.Combine(reservationsRoot,"owned-backends",p.Validate().NamespaceKey,"complete-restore-output-decoded.observed.json"))?0:301989888L,RuntimeConnectionLimit=4,PostgresProcessIdentity=new(config["ProcessId"]!.GetValue<int>(),config["StartedUtcTicks"]!.GetValue<long>(),Text("ExecutablePath"),Text("ExecutableSha256")),SuperviseInfrastructureProcess=p=>supervised.Add(p),AuthorizeAccess=(cap,dest,mode)=>(access??throw new InvalidOperationException("Access subject missing")).Require(cap,dest,mode),PhysicalTimeout=TimeSpan.FromSeconds(30),SuperviseOwnedHelperProcess=p=>supervised.Add(p)};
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
 foreach(var mode in new[]{"read","provision"})rules.Add(new("nats-process",mode,nats));
 rules.Add(new("nats-config","write",Path.Combine(reservationsRoot,"nats-infrastructure",Text("InfrastructureInstance"),"nats.conf")));
 rules.Add(new("nats-auth","connect","nats://127.0.0.1:14222/"+t.NatsAccount));
 foreach(var mode in new[]{"connect","subscribe","publish"})rules.Add(new("nats-control",mode,"nats://127.0.0.1:14222/IFM_SYS_"+Text("InfrastructureInstance")));
 active=plan;access=new(new(1,new(id,generation,lease.Epoch,h,h),rules.ToArray()),()=>new ControllerEffectFence(store,lease).Require(active!.Attempt,effectKind));
 var originalBudget=originalBudgets.BeginValidation(current.StartOperationId,h,new JsonObject{{"schemaVersion",2},{"caseSha256",h}},current.AcceptedAtUtc);originalBudgets.BindRun(originalBudget,id,generation);return plan;
}
async Task<CaseResourceBackendObservation> Retire(CaseResourcePlan plan)
{
 var state=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)!;var op=Guid.NewGuid();
 var effects=(state.Effects??[]).Select(e=>e with{Status="Complete",FinishedAtUtc=DateTimeOffset.UtcNow}).Append(new ControlEffectWitness(Guid.NewGuid(),plan.Attempt.RunId,plan.Attempt.Generation,lease.Epoch,"ResetFresh","Pending",DateTimeOffset.UtcNow)).ToArray();
 var retiredState=state with{Current=state.Current! with{Phase=ControlPhase.Terminal,Worker=ControlWorkerState.Joined,Reconciliation=ControlReconciliation.NotRequired,Evidence=ControlEvidenceState.Complete,AdmissionClosed=true},ActiveReset=new(plan.Attempt.RunId,plan.Attempt.Generation,lease.Epoch,op),Effects=effects};
 store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(retiredState,WorkerBridgeFiles.Json)!.AsObject());
 effectKind="ResetFresh";active=plan with{Attempt=plan.Attempt with{EffectOperationId=op}};
 var directory=Path.Combine(runtime,"preserved",plan.Attempt.RunId.ToString("N"));CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);
 var original=Path.Combine(directory,"actual-source-actor-control.json");await WorkerBridgeFiles.WriteImmutableAsync(original,store.Read().State,default);
 if(actualSourceResult is not{Joined:true,Before.Complete:true,After.Complete:true} a||a.Before.HasFinancialEffects||a.After.HasFinancialEffects||a.Before.FinancialStateSha256!=a.After.FinancialStateSha256)throw new InvalidDataException("JOURNAL.RETIRE.ACTUAL_SOURCE_CLOSURE_REQUIRED");
 var sourcePath=Path.Combine(directory,"actual-source-journal.json");await WorkerBridgeFiles.WriteImmutableAsync(sourcePath,a,default);
 var readPath=Path.Combine(directory,"actual-source-read-models.json");await WorkerBridgeFiles.WriteImmutableAsync(readPath,a.After,default);
 var proofPath=Path.Combine(directory,"actual-nonfinancial-effect-proof.json");await WorkerBridgeFiles.WriteImmutableAsync(proofPath,new CaseNonFinancialEffectProof(1,plan.Attempt.RunId,plan.Attempt.Generation,h,h,selection.ProfileManifestSha256,false,false,0,0,a.Before.FinancialStateSha256,a.After.FinancialStateSha256),default);
 CaseResourceOriginalPin PinRole(string role,string file)=>new(role,file,new FileInfo(file).Length,Hash(File.ReadAllBytes(file)));
 var observationsPath=Path.Combine(directory,"actual-controller-readonly-observations.json");await WorkerBridgeFiles.WriteImmutableAsync(observationsPath,controllerObservationEvidence??throw new InvalidDataException("JOURNAL.RETIRE.OBSERVATION_PROOF_REQUIRED"),default);
 var supervisionPath=Path.Combine(directory,"actual-source-supervision.json");var originalSupervision=Path.Combine(plan.Validate().MutableDirectory,"native-source-journal","actual-source-supervision.json");var supervisionBytes=File.ReadAllBytes(originalSupervision);if(supervisionBytes.Length>1048576)throw new InvalidDataException("JOURNAL.RETIRE.SUPERVISION_BOUND");await WorkerBridgeFiles.WriteImmutableAsync(supervisionPath,JsonNode.Parse(supervisionBytes)!,default);
 var originals=new[]{PinRole("WorkerFinalization",original),PinRole("StrategyAuditSource",sourcePath),PinRole("StrategyReadModels",readPath),PinRole("EffectAudit",proofPath),PinRole("WorkerFinalization",sourcePath),PinRole("WorkerFinalization",observationsPath),PinRole("WorkerFinalization",supervisionPath)};
#if CALLER_CANCELLATION_PROBE
 var cancelledPath=Path.Combine(directory,"actual-caller-cancellation.json");await WorkerBridgeFiles.WriteImmutableAsync(cancelledPath,callerCancellationReceipt??throw new InvalidDataException("JOURNAL.RETIRE.CANCELLATION_RECEIPT_REQUIRED"),default);originals=[..originals,PinRole("WorkerFinalization",cancelledPath)];
#endif
 var manifest=new CaseResourcePreservationManifest(2,plan.Attempt.RunId,plan.Attempt.Generation,h,h,true,true,false,[],originals,false);
 var path=Path.Combine(directory,"preservation-manifest.json");await WorkerBridgeFiles.WriteImmutableAsync(path,manifest,default);
 var witness=new CaseResourceRetirementEvidence(path,Hash(await File.ReadAllBytesAsync(path)));
 var template=JsonSerializer.Deserialize<NativeMappingInvocation>(File.ReadAllBytes(admission.NativeInvocation.Path))??throw new InvalidDataException("JOURNAL.RETIRE.ORIGINAL_PROFILE_REQUIRED");
 var administrative=originalBudgets;
 var adminBudget=administrative.BeginAdministrativeReset(op,h,plan.Attempt.RunId,plan.Attempt.Generation);
 await using var adminMonitor=NativeJournalAdministrativeMonitor.Start(administrative,active.Attempt,()=>backend.GetOwnedObservationScope(active,()=>new ControllerEffectFence(store,lease).Require(active.Attempt,"ResetFresh")));
 var result=await adminBudget.Owner.RunIoAsync(ct=>backend.RetireAsync(active,witness,ct),adminBudget.Owner.AdmissionToken);checks.Add("ActualDatabaseArchiveDecodeAndAuthorityRetired");
 var again=await adminBudget.Owner.RunIoAsync(ct=>backend.RetireAsync(active,witness,ct),adminBudget.Owner.AdmissionToken);if(JsonSerializer.Serialize(again)!=JsonSerializer.Serialize(result))throw new InvalidDataException("Retirement retry changed original receipt");checks.Add("ExactRetirementIntentIdempotent");
 await adminBudget.Owner.RunIoAsync(async ct=>{await using var db=new NpgsqlConnection(admin.ConnectionString);await db.OpenAsync(ct);await using var command=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_database WHERE datname=@db),EXISTS(SELECT 1 FROM pg_roles WHERE rolname=@role)",db);command.Parameters.AddWithValue("db",plan.Validate().PostgresDatabase);command.Parameters.AddWithValue("role",plan.Validate().RuntimePrincipal);await using var reader=await command.ExecuteReaderAsync(ct);if(!await reader.ReadAsync(ct)||reader.GetBoolean(0)||reader.GetBoolean(1))throw new InvalidDataException("Retired database/principal remains");return true;},adminBudget.Owner.AdmissionToken);checks.Add("IndependentDatabasePrincipalAbsenceReadback");
 await adminMonitor.DisposeAsync();var adminJoined=await adminBudget.Owner.JoinAsync(CancellationToken.None);if(!adminJoined)throw new InvalidDataException("JOURNAL.RETIRE.ADMIN_UNJOINED");
 await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(directory,"actual-retirement-monitor.json"),new{adminMonitor.Evidence,Joined=adminJoined,Supervision=adminBudget.Owner.Snapshot()},default);return result;
}

Exception? failure=null;Exception? retirementFailure=null;bool prepared=false,probeJoined=false;object? retirement=null;object? qualification=null;long peakBytes=0;int peakProcesses=0;var watch=Stopwatch.StartNew();
try
{
 var plan=Begin(1);var receipt=await backend.PrepareAsync(plan);prepared=true;checks.Add("ActualOwnedBackendProvisioned");
 if(receipt.NatsProcessIdentity is null||receipt.NatsAccount.Length==0)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.NATS_REQUIRED");
 _=await backend.AuthenticateAsync(plan);checks.Add("ActualHbaMarkerSystemIdentifierProcessAuthentication");
 var handles=JsonNode.Parse(await File.ReadAllBytesAsync(receipt.RuntimeSecretFile))!;var password=await File.ReadAllTextAsync(handles["Postgres"]!.GetValue<string>());
 var client=new NpgsqlConnectionStringBuilder(admin.ConnectionString){Database=receipt.PostgresDatabase,Username=receipt.RuntimePrincipal,Password=password};
 string marker;await using(var db=new NpgsqlConnection(client.ConnectionString)){
  await db.OpenAsync();await using var query=new NpgsqlCommand("SELECT current_database(),current_user,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication,r.rolconnlimit,shobj_description(d.oid,'pg_database'),(SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema')) FROM pg_roles r CROSS JOIN pg_database d WHERE r.rolname=current_user AND d.datname=current_database()",db);await using var rows=await query.ExecuteReaderAsync();
  if(!await rows.ReadAsync()||rows.GetString(0)!=receipt.PostgresDatabase||rows.GetString(1)!=receipt.RuntimePrincipal||Enumerable.Range(2,4).Any(rows.GetBoolean)||rows.GetInt32(6)!=4||rows.IsDBNull(7)||rows.GetInt64(8)!=0)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.FRESH_RESTRICTED_ROLE_AND_MARKER_REQUIRED");marker=rows.GetString(7);
 }checks.Add("FreshEmptyDatabaseExactRestrictedRoleAndFourConnectionCap");
 var foreign=new NpgsqlConnectionStringBuilder(client.ConnectionString){Database="postgres"};try{await using var rejected=new NpgsqlConnection(foreign.ConnectionString);await rejected.OpenAsync();throw new InvalidDataException("NATIVE_JOURNAL_PROBE.FOREIGN_DATABASE_PERMITTED");}catch(PostgresException error)when(error.SqlState=="28000"){checks.Add("ActualRuntimeHbaRejectsForeignDatabase");}
 using var sampler=new Ifm.SnapshotNormalQualification.NativeJournalProcessSampler(TimeSpan.FromSeconds(5));using var stop=new CancellationTokenSource();
 var self=Process.GetCurrentProcess();var selfPin=new TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerProcessIdentity(self.Id,self.StartTime.ToUniversalTime().Ticks,self.MainModule!.FileName,Hash(await File.ReadAllBytesAsync(self.MainModule.FileName)));
 var monitor=Task.Run(async()=>{while(!stop.IsCancellationRequested){var scope=backend.GetOwnedObservationScope(plan,()=>new ControllerEffectFence(store,lease).Require(plan.Attempt,"Prepare"));var observed=sampler.Read(scope,new[]{selfPin}.Concat(NativePins()).ToArray());long memory=0;foreach(var item in observed){try{using var process=Process.GetProcessById(item.Pid);memory=checked(memory+process.PrivateMemorySize64);}catch(ArgumentException)when(!item.RequiredAlive){}}InterlockedExtensions.Max(ref peakBytes,memory);InterlockedExtensions.Max(ref peakProcesses,observed.Count);if(memory>admission.MaximumPrivateBytes||watch.ElapsedMilliseconds>admission.MaximumControllerMilliseconds)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.PHYSICAL_BUDGET_EXCEEDED");await Task.Delay(500,stop.Token);}});
 Exception? originalSourceFailure=null;
 try{
  qualification=await RunSourceAsync(client.ConnectionString,plan,receipt,admission,monitor);
  probeJoined=true;
  #if CALLER_CANCELLATION_PROBE
  checks.Add("ActualCallerCancellationAfterSourceDrivingAcknowledgments_JoinedPartialSource_NotFullQualification");
#else
  checks.Add("ActualNativeNormalProducerActorOriginalJournalBeforeAcknowledgment");
#endif

 }catch(Exception error){originalSourceFailure=error;throw;}
 finally{stop.Cancel();await NativeJournalMonitorJoin.JoinAsync(monitor,stop,originalSourceFailure);}
}
catch(Exception error){failure=error;probeJoined=sourceWholeOwnerJoined&&actualSourceResult?.Joined==true;}
finally
{
 if(prepared&&probeJoined&&active is{} owned){try{retirement=await Retire(owned);checks.Add("ActualOwnedDatabasePrincipalArchivedAndRetired");}catch(Exception error){retirementFailure=error;failure??=error;}}
}
#if CALLER_CANCELLATION_PROBE
await Write(new{Schema="IFM.SP16.NativeJournalOwnedCallerCancellationResult.v1",Status=failure is null&&callerCancellationQualified?"Cancelled":"Failed",Scope="OwnedActualCallerCancellationDiagnosticOnly_NotFullSourceAccepted",CallerCancellation=callerCancellationReceipt,CallerCancellationWatcherFailure=callerCancellationWatcherFailure,FullSourceAccepted=false,Checks=checks
#else
await Write(new{Schema="IFM.SP16.NativeJournalOwnedResult.v1",Status=failure is null?"Passed":"Failed",Scope="OwnedNonFinancialSourceComponentOnly",Checks=checks
#endif
,ProbeJoined=probeJoined,Retirement=retirement,RetirementFailureCategory=retirementFailure?.GetType().Name,RetirementFailureMessage=retirementFailure?.Message,RetirementFailureStack=retirementFailure?.StackTrace,Qualification=qualification,ActualElapsedMilliseconds=watch.Elapsed.TotalMilliseconds,PeakPrivateBytes=peakBytes,PeakProcessCount=peakProcesses,FailureCategory=failure?.GetType().Name,FailureMessage=failure?.Message is{} message?message[..Math.Min(message.Length,8192)]:null,SqlState=(failure as PostgresException)?.SqlState,FailureStack=failure?.StackTrace,SecondaryMonitorFailure=failure?.Data["NATIVE.JOURNAL.MONITOR_JOIN_FAILURE"],Access=access?.Snapshot(),CleanupAccess=cleanup.Snapshot(),SourceBusinessAdmissionObserved=actualSourceResult?.ActualSource is not null,SourceWholeOwnerJoined=sourceWholeOwnerJoined,ActualSourceOperation=actualSourceResult,ControllerReadonlyObservation=controllerObservationEvidence,StrategyEvaluated=false,BrokerOrFinancialOwnerStarted=false,FinancialLifecycleExecuted=false,OriginalClusterStarted=false});
return failure is null?0:2;
async Task Write(object value){Directory.CreateDirectory(Path.GetDirectoryName(output)!);await using var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);await JsonSerializer.SerializeAsync(file,value,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);Console.WriteLine(JsonSerializer.Serialize(new{Evidence=output,ChecksPassed=checks.Count,FinancialLifecycleExecuted=false}));}
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));

WorkerProcessIdentity[] NativePins(){lock(nativeProcessPins)return nativeProcessPins.ToArray();}
async Task<NativeJournalOperationResult> RunSourceAsync(string runtimeConnection,CaseResourcePlan plan,CaseResourceBackendReceipt provision,NativeJournalProbeAdmission admitted,Task physicalMonitor)
{
 var template=JsonSerializer.Deserialize<NativeMappingInvocation>(File.ReadAllBytes(admitted.NativeInvocation.Path))??throw new InvalidDataException("JOURNAL.NATIVE_TEMPLATE_REQUIRED");
 if(template.StrategyEvaluationAllowed||template.FinancialExecutionAllowed)throw new InvalidDataException("JOURNAL.NONFINANCIAL_TEMPLATE_REQUIRED");
 var physical=SupervisionProfile.Read(File.ReadAllBytes(template.PhysicalProfile.Path),template.PhysicalProfile.Sha256);
 if(physical.TotalSeconds!=240||physical.CleanupReserveSeconds!=60||physical.DatabaseConnections!=4)throw new InvalidDataException("JOURNAL.EXACT_ORIGINAL_MAPPING_BUDGET_REQUIRED");
 var originalBudget=originalBudgets.Find(plan.Attempt.RunId,plan.Attempt.Generation)??throw new InvalidDataException("JOURNAL.ORIGINAL_BOUND_BUDGET_REQUIRED");
 var sourceOwner=originalBudget.Owner;if(sourceOwner.Profile.Sha256!=physical.Sha256)throw new InvalidDataException("JOURNAL.ORIGINAL_PROFILE_CHANGED");sourceOwner.RequireAdmission();
 using var ingressMeters=new Ifm.SnapshotNativeIngressMetrics.NativeJournalIngressMeters(sourceOwner);
 var readsBefore=store.CurrentReadMeasurements;long drivingFenceCalls=0,drivingFenceTicks=0,maximumDrivingFenceTicks=0;
 void RequireSourceFence(){var measure=sourceOwner.Snapshot().Phase=="SourceJournalDriving";var start=Stopwatch.GetTimestamp();try{new ControllerEffectFence(store,lease).Require(plan.Attempt,"Prepare");}finally{if(measure){var elapsed=Stopwatch.GetTimestamp()-start;Interlocked.Increment(ref drivingFenceCalls);Interlocked.Add(ref drivingFenceTicks,elapsed);InterlockedExtensions.Max(ref maximumDrivingFenceTicks,elapsed);}}}
 await using var monitorBinding=new NativeJournalMonitorBinding(sourceOwner,physicalMonitor);
 var clock=new ReplayTimeProvider(template.Request.InitialUtc,new(plan.Attempt.RunId,plan.Attempt.Generation),64);var barrier=new ReplayCausalBarrier(clock.Identity,4096);var causal=new ReplayCausalWorkRegistry(clock,barrier);
 var mutable=Path.Combine(plan.Validate().MutableDirectory,"native-source-journal");Directory.CreateDirectory(mutable);
 var request=template.Request with{RunId=plan.Attempt.RunId,Generation=plan.Attempt.Generation,ControllerEpoch=lease.Epoch,NativeEpoch=clock.WorkerGenerationId,SubmittedRequestSha256=h,CaseSha256=h,MutableDirectory=mutable};
 var scope=new NativeJournalSourceScope(request.RunId,request.Generation,request.NativeEpoch,Guid.NewGuid(),new(request.RunId,request.Source.ValueDate,request.Source.Contract,"RawWithInitialBarCalibration.v1"),new(4096,64,64,4096,1048576,2097152,4194304,16777216,64,100000),65536,67108864);
 var rootSourceAdmission=Path.Combine(mutable,"source-admission.json");await WorkerBridgeFiles.WriteImmutableAsync(rootSourceAdmission,new NativeJournalOwnerAdmission("IFM.SP16.NativeSourceJournalAdmission.v1",true,true,"NativeSourceJournalOnly",OwnedNativeJournalSourceSession.RequestSha256(request),false,OwnedNativeJournalSourceSession.EmptyHistoryMode),default);
 WorkerPinnedFile Pin(NativeJournalProbeFile p)=>new(p.Path,p.Length,p.Sha256);WorkerPinnedFile PinFile(string path)=>new(path,new FileInfo(path).Length,Hash(File.ReadAllBytes(path)));
 await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(mutable,"actual-source-request.json"),request,default);await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(mutable,"actual-source-scope.json"),scope,default);
 var sourceAdmission=PinFile(rootSourceAdmission);var calibration=Pin(admitted.Calibration);
 using var sourceAccess=new CaseAccessSession(Ifm.SnapshotNativeJournalProjectionAccess.NativeJournalProjectionAccess.Extend(NativeJournalAccess.Policy(request,sourceAdmission,calibration,plan.Bindings),plan.Bindings),RequireSourceFence);
 NormalEffectAccess.Install(sourceAccess);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
 var handles=JsonNode.Parse(File.ReadAllBytes(provision.RuntimeSecretFile))!;string Secret(string key)=>File.ReadAllText(handles[key]!.GetValue<string>());
 var credentials=new Dictionary<string,string>{{"DOTNET_ENVIRONMENT","Development"},{"ASPNETCORE_ENVIRONMENT","Development"},{"POSTGRES_DEV_KEY",JsonSerializer.Serialize(new{userid=provision.RuntimePrincipal,password=Secret("Postgres")})},{"NATS_NORMAL_AUDIT_KEY",JsonSerializer.Serialize(new{userid=provision.RuntimePrincipal,password=Secret("Nats")})}};
 var prior=credentials.Keys.ToDictionary(k=>k,Environment.GetEnvironmentVariable);foreach(var pair in credentials)Environment.SetEnvironmentVariable(pair.Key,pair.Value);
 try{
  var bindings=new NormalAuditPrivateBindings(plan.Bindings,provision,physical,"Development",k=>credentials.GetValueOrDefault(k));
  var verified=await NativeJournalPoolBinding.VerifyOwnedPostgresAsync(bindings,sourceOwner,sourceOwner.AdmissionToken);
  var component=NormalAuditComponentProfile.Read(Pin(admitted.NormalComponentProfile));
  using var observation=await Ifm.SnapshotNativeJournalControllerObservation.NativeJournalControllerObservationPort.BindAsync(admin.ConnectionString,Text("Administrator"),Text("PostgresSystemIdentifier"),plan,provision,scope,new NativeJournalInstrumentSource(request.Dataset,request.Source.Publisher,request.Source.Instrument),sourceOwner,access??throw new InvalidOperationException("Controller access missing"),()=>new ControllerEffectFence(store,lease).Require(plan.Attempt,"Prepare"),sourceOwner.AdmissionToken);
#if CALLER_CANCELLATION_PROBE
  using var caller=new CancellationTokenSource();using var linkedCaller=CancellationTokenSource.CreateLinkedTokenSource(caller.Token,sourceOwner.AdmissionToken);using var watcherStop=new CancellationTokenSource();
  var actualOperation=Ifm.SnapshotNativeJournalControllerObservation.NativeJournalControllerObservedOperation.RunAsync(
#else
  actualSourceResult=await Ifm.SnapshotNativeJournalControllerObservation.NativeJournalControllerObservedOperation.RunAsync(
#endif
request,sourceOwner,sourceAccess,clock,barrier,causal,bindings,component.Manifest.Nats,verified,scope,template.Effects,new(128,1048576,100000),sourceAdmission,calibration,Path.GetDirectoryName(calibration.Path)!,observation,()=>{RequireSourceFence();if(physicalMonitor.IsFaulted)throw physicalMonitor.Exception!;},identity=>{lock(nativeProcessPins)nativeProcessPins.Add(new(identity.ProcessId,identity.StartedUtcTicks,identity.ExecutablePath,request.Executable.Sha256));} ,
#if CALLER_CANCELLATION_PROBE
  linkedCaller.Token);
  var cancellationWatch=Ifm.SnapshotNativeJournalController.NativeJournalCancellationController.ObserveDrivingAsync(sourceOwner,caller,actualOperation,watcherStop.Token);
  var observedCancellation=await Ifm.SnapshotNativeJournalController.NativeJournalCancellationController.AwaitActualAndWatcherAsync(actualOperation,cancellationWatch,watcherStop);
  actualSourceResult=observedCancellation.Actual;callerCancellationReceipt=observedCancellation.Receipt;callerCancellationWatcherFailure=observedCancellation.WatcherFailure;
#else
  sourceOwner.AdmissionToken);
#endif
  controllerObservationEvidence=new{IdentityReceipts=observation.IdentityReceipts,Access=observation.AccessEvidence,NotRegisteredInSourceDi=true,NormalIngressMeters=ingressMeters.Snapshot(),ControlReadsBefore=readsBefore,ControlReadsAfter=store.CurrentReadMeasurements,ImmutableReadReuse=store.ImmutableReadReuseMeasurements,ControlReadStages=store.ReadStageMeasurements,ControllerFenceTotals=ControllerEffectFence.Observe(store),DrivingAuthorityFences=new{Calls=drivingFenceCalls,ElapsedTicks=drivingFenceTicks,MaximumTicks=maximumDrivingFenceTicks,Frequency=Stopwatch.Frequency}};
  await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(mutable,"controller-readonly-observation.json"),controllerObservationEvidence,default);observation.Dispose();
  sourceOwner.SealAdmission("SOURCE.JOURNAL.COMPONENT_END");await monitorBinding.DisposeAsync();var joined=await sourceOwner.JoinAsync(CancellationToken.None);sourceWholeOwnerJoined=joined;var supervision=sourceOwner.Snapshot();
  await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(mutable,"actual-source-supervision.json"),new{Joined=joined,Snapshot=supervision,Access=sourceAccess.Snapshot(),ExternalMonitorFailure=monitorBinding.Failure},default);
  if(!actualSourceResult.Joined||!joined||supervision.UnjoinedEffects!=0||supervision.OwnedExpectedWaits!=0||supervision.UntrackedPhysicalEffects)throw new InvalidDataException("JOURNAL.ACTUAL_SOURCE_UNJOINED");
#if CALLER_CANCELLATION_PROBE
  if(supervision.Failure is not null||supervision.CompletedFaultedEffects!=0)throw new InvalidDataException("JOURNAL.CANCELLATION.ORIGINAL_SUPERVISION_FAILED:"+actualSourceResult.PrimaryFailure+";watcher:"+callerCancellationWatcherFailure);
  Ifm.SnapshotNativeJournalController.NativeJournalCancellationController.RequireCancelledPartial(callerCancellationReceipt,actualSourceResult.Accepted,actualSourceResult.PrimaryFailure,actualSourceResult.CleanupFailure,actualSourceResult.Before?.Complete==true,actualSourceResult.After?.Complete==true,actualSourceResult.Before?.HasFinancialEffects!=false||actualSourceResult.After?.HasFinancialEffects!=false,actualSourceResult.Before?.FinancialStateSha256==actualSourceResult.After?.FinancialStateSha256);
  callerCancellationQualified=true;
#else
  if(!actualSourceResult.Accepted)throw new InvalidDataException("JOURNAL.SOURCE_OPERATION_FAILED:"+actualSourceResult.PrimaryFailure+";cleanup:"+actualSourceResult.CleanupFailure);
#endif
  if(supervision.Failure is not null||supervision.CompletedFaultedEffects!=0)throw new InvalidDataException("JOURNAL.SOURCE_SUPERVISION_FAILED");
  return actualSourceResult;
 }finally{foreach(var pair in prior)Environment.SetEnvironmentVariable(pair.Key,pair.Value);}
}
