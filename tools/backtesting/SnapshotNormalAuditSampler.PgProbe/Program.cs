using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Ifm.SnapshotNormalQualification;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length!=3||args[0]!="--probe"||File.Exists(args[2]))throw new ArgumentException("--probe <owned-private-postgres.json> <NEW-proof.json>");
var elapsed=Stopwatch.StartNew();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
var config=WorkerV2Files.ReadJson<JsonObject>(Path.GetFullPath(args[1]),65536);string Text(string k)=>config[k]!.GetValue<string>();
if(Text("Schema")!="IFM.W04.PrivateComponentPostgres.v1"||config["OriginalClusterStarted"]!.GetValue<bool>())throw new InvalidDataException("PRIVATE_PG_OWNER_REQUIRED");
var component=Text("ComponentRoot");WorkerV2Files.Within(component,args[1]);WorkerV2Files.Within(component,Text("DataDirectory"));
var marker=WorkerV2Files.Read(WorkerV2Files.Within(component,Text("InfrastructureMarkerPath")),65536);if(WorkerV2Files.Hash(marker)!=Text("InfrastructureMarkerSha256"))throw new InvalidDataException("PRIVATE_MARKER_HASH");
var pin=new WorkerProcessIdentity(config["ProcessId"]!.GetValue<int>(),config["StartedUtcTicks"]!.GetValue<long>(),Text("ExecutablePath"),Text("ExecutableSha256"));
var scope=new CaseOwnedResourceObservationScope(Guid.NewGuid(),1,[new(pin.ProcessId,pin.ProcessStartedUtcTicks,pin.ExecutablePath,pin.ExecutableSha256)],[],0);
var secret=WorkerV2Files.Read(WorkerV2Files.Within(component,Text("AdministratorSecretFile")),4096);
var connection=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database="postgres",Username=Text("Administrator"),Password=Encoding.UTF8.GetString(secret),Pooling=false,Timeout=3,CommandTimeout=3};
int actualBackend;IReadOnlyList<OwnedProcessIdentity> observed;
using(var sampler=new NormalAuditOwnedProcessSampler(TimeSpan.FromSeconds(5)))
{
 await using(var db=new NpgsqlConnection(connection.ConnectionString))
 {
  await db.OpenAsync(timeout.Token);await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,timeout.Token);
  await using(var set=new NpgsqlCommand("SET TRANSACTION READ ONLY",db,tx))await set.ExecuteNonQueryAsync(timeout.Token);
  await using(var query=new NpgsqlCommand("SELECT pg_backend_pid(),current_setting('data_directory'),(pg_control_system()).system_identifier::text,current_setting('transaction_read_only')",db,tx))
  {await using var row=await query.ExecuteReaderAsync(timeout.Token);if(!await row.ReadAsync(timeout.Token))throw new InvalidDataException("SQL_IDENTITY_REQUIRED");actualBackend=row.GetInt32(0);if(!Path.GetFullPath(row.GetString(1)).Equals(Path.GetFullPath(Text("DataDirectory")),StringComparison.OrdinalIgnoreCase)||row.GetString(2)!=Text("PostgresSystemIdentifier")||row.GetString(3)!="on")throw new InvalidDataException("PRIVATE_SQL_IDENTITY_OR_READONLY");}
  observed=sampler.Read(scope,[WorkerV2Files.CurrentProcess()]);if(!observed.Any(p=>p.Pid==actualBackend)||!observed.Any(p=>p.Pid==pin.ProcessId))throw new InvalidDataException("REAL_SQL_BACKEND_NOT_AUTHENTICATED");
  await tx.CommitAsync(timeout.Token);
 }
 var after=sampler.Read(scope,[WorkerV2Files.CurrentProcess()]);
 bool Refuses(WorkerProcessIdentity wrong){using var guard=new NormalAuditOwnedProcessSampler();try{guard.Read(scope with{Processes=[new(wrong.ProcessId,wrong.ProcessStartedUtcTicks,wrong.ExecutablePath,wrong.ExecutableSha256)]},[]);return false;}catch(SupervisionException){return true;}}
 if(!Refuses(pin with{ProcessStartedUtcTicks=pin.ProcessStartedUtcTicks-1})||!Refuses(pin with{ExecutableSha256=new('0',64)}))throw new InvalidDataException("WRONG_OWNER_NOT_REJECTED");
 timeout.Token.ThrowIfCancellationRequested();if(elapsed.Elapsed>TimeSpan.FromSeconds(5))throw new InvalidDataException("WHOLE_NATIVE_SAMPLER_PROBE_BUDGET");
 WorkerV2Files.WriteImmutable(Path.GetFullPath(args[2]),new{Schema="IFM.SP11b.OwnedNativeSamplerPgProbe.v1",Accepted=true,Scope="Read-only private PG native process sampler; no W04 business admission or strategy",Postmaster=pin,ActualSqlBackend=actualBackend,Observed=observed,AfterConnectionClosed=after,ReadOnlyConnectionClosed=true,WrongStartRejected=true,WrongHashRejected=true,PhysicalMilliseconds=elapsed.Elapsed.TotalMilliseconds,DatabaseChanged=false,DevelopmentStarted=false,FinancialLifecycleRun=false});
}
Console.WriteLine("Owned native sampler read-only PostgreSQL probe passed");return 0;