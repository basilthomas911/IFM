using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
if(args.Length!=2)throw new ArgumentException("<exact private fresh owner.json> <new evidence.json>");
var ownerPath=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);if(File.Exists(output))throw new IOException("Evidence must be new");
var owner=JsonNode.Parse(await File.ReadAllBytesAsync(ownerPath))!;
string S(string k)=>owner[k]!.GetValue<string>();
if(S("Schema")!="IFM.W04.PrivateComponentPostgres.v1"||!S("ComponentRoot").Contains("w04-framework-transactions-20261218-01",StringComparison.Ordinal)||owner["OriginalClusterStarted"]!.GetValue<bool>())throw new InvalidDataException("Exact new component fixture required");
var config=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database="postgres",Username=S("Administrator"),Password=await File.ReadAllTextAsync(S("AdministratorSecretFile")),Pooling=false};
var checks=new List<string>();var route=$"postgres://127.0.0.1:15432/postgres/{config.Username}";
await using var admin=new NpgsqlConnection(config.ConnectionString);await admin.OpenAsync();
await using(var command=new NpgsqlCommand("SELECT system_identifier::text FROM pg_control_system()",admin))if((string)(await command.ExecuteScalarAsync())! !=S("PostgresSystemIdentifier"))throw new InvalidDataException("Private server identity mismatch");
await Sql(admin,"CREATE TABLE public.w04_canary(value integer NOT NULL)");
foreach(var enabled in new[]{false,true})await Exercise(enabled,false);
var session=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,new string('a',64),new string('b',64)),[new("postgres-application","connect",route),new("postgres-application","write",route)]),()=>{});
NormalEffectAccess.Install(session);
foreach(var enabled in new[]{false,true})await Exercise(enabled,true);
await using(var connection=new NpgsqlConnection(config.ConnectionString))
{
 await connection.OpenInstrumentedAsync();var transaction=await connection.BeginInstrumentedTransactionAsync();
 await Sql(connection,"INSERT INTO public.w04_canary(value) VALUES (999)",transaction);session.Seal();
 var denied=false;try{await transaction.CommitInstrumentedAsync();}catch(CaseAccessException){denied=true;}
 if(!denied||await Count(999)!=0)throw new InvalidDataException("Sealed commit was not rejected before server commit");checks.Add("CommitAfterSealRejectedBeforeSqlCommit");
 await transaction.RollbackInstrumentedAsync();await transaction.TrackDisposal().DisposeAsync();await connection.TrackDisposal().DisposeAsync();
 if(await Count(999)!=0)throw new InvalidDataException("Owned rollback did not preserve transaction isolation");checks.Add("OwnedRollbackAndDisposalAfterSealCompleted");
}
var snapshot=session.Snapshot();if(!snapshot.OriginalReceipts.Any(x=>x.Kind=="CleanupObserved"))throw new InvalidDataException("Actual cleanup observation missing");
var evidence=new{Version=1,Status="Passed",Scope="FreshPrivateNonFinancialSqlCanaryOnly",Checks=checks,OwnerPath=ownerPath,OwnerSha256=Hash(await File.ReadAllBytesAsync(ownerPath)),StorageAssemblyPath=typeof(PostgresTelemetry).Assembly.Location,StorageAssemblySha256=Hash(await File.ReadAllBytesAsync(typeof(PostgresTelemetry).Assembly.Location)),Audit=snapshot,NormalApplicationStarted=false,CoreDiConstructed=false,FinancialLifecycleExecuted=false,OriginalClusterStarted=false};
await using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(file,evidence,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);}
Console.WriteLine(JsonSerializer.Serialize(new{Status="Passed",ChecksPassed=checks.Count,Evidence=output,NormalApplicationStarted=false}));
async Task Exercise(bool telemetry,bool guarded)
{
 using var listener=telemetry?new ActivityListener{ShouldListenTo=s=>s.Name==PostgresTelemetry.SourceName,Sample=(ref ActivityCreationOptions<ActivityContext> _) =>ActivitySamplingResult.AllData}:null;
 if(listener is not null)ActivitySource.AddActivityListener(listener);
 var value=(guarded?200:100)+(telemetry?10:0);
 using(var connection=new NpgsqlConnection(config.ConnectionString))
 {connection.OpenInstrumented();using var transaction=connection.BeginInstrumentedTransaction();await Sql(connection,$"INSERT INTO public.w04_canary(value) VALUES ({value})",transaction);transaction.CommitInstrumented();transaction.TrackDisposal().Dispose();connection.TrackDisposal().Dispose();}
 if(await Count(value)!=1)throw new InvalidDataException("Synchronous commit semantics differ");
 await using(var connection=new NpgsqlConnection(config.ConnectionString))
 {await connection.OpenInstrumentedAsync();var transaction=await connection.BeginInstrumentedTransactionAsync();await Sql(connection,$"INSERT INTO public.w04_canary(value) VALUES ({-value})",transaction);await transaction.RollbackInstrumentedAsync();await transaction.TrackDisposal().DisposeAsync();await connection.TrackDisposal().DisposeAsync();}
 if(await Count(-value)!=0)throw new InvalidDataException("Asynchronous rollback semantics differ");
 checks.Add($"{(guarded?"Guarded":"DefaultNoGuard")}.Telemetry{telemetry}.SyncCommitAndAsyncRollback");
}
async Task<long> Count(int value){await using var command=new NpgsqlCommand("SELECT count(*) FROM public.w04_canary WHERE value=@v",admin);command.Parameters.AddWithValue("v",value);return (long)(await command.ExecuteScalarAsync())!;}
static async Task Sql(NpgsqlConnection c,string sql,NpgsqlTransaction? tx=null){await using var command=new NpgsqlCommand(sql,c,tx);await command.ExecuteNonQueryAsync();}
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
