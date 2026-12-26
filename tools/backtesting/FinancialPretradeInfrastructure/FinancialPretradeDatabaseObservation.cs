using System.Data;
using System.Text;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed record PretradeTableOriginal(string Schema,string Table,string[] Rows);
public sealed record PretradeDatabaseOriginal(Guid RunId,long Generation,string Database,string Principal,string SystemIdentifier,long RuntimeSessions,PretradeTableOriginal[] Tables);
public static class FinancialPretradeDatabaseBounds
{
 // The selected normal market-data and financial schema has 348 tables. Keep a finite,
 // explicitly qualified ceiling with one overflow sentinel; never truncate inventory.
 public const int MaximumTables=512;
 public const string InventorySql="SELECT schemaname,tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%' ORDER BY 1,2 LIMIT 513";
 public const long MaximumRows=32768;
 public const int MaximumRowBytes=4194304;
 public const long MaximumTotalRowBytes=268435456;
 public static void RequireRowsAndBytes(long rows,int rowBytes,long totalBytes){if(rows<0||rows>MaximumRows||rowBytes<0||rowBytes>MaximumRowBytes||totalBytes<0||totalBytes>MaximumTotalRowBytes)throw new InvalidDataException("PRETRADE.OBSERVATION.ROW_BYTE_BOUND");}
 public static void RequireTableCount(int observed){if(observed<0||observed>MaximumTables)throw new InvalidDataException("PRETRADE.OBSERVATION.TABLE_BOUND");}
}
public sealed partial class FinancialPretradeW04Resources
{
 public async Task<WorkerPinnedFile> ObserveJoinedDatabaseAsync(ControlAttemptAddress at,WorkerProcessIdentity joinedChild,string output,CancellationToken token)
 {
  if(WorkerV2Files.IsAlive(joinedChild))throw new InvalidDataException("PRETRADE.OBSERVATION.CHILD_NOT_JOINED");
  var plan=Plan(at);var target=plan.Validate();using var entered=Enter(plan,"DrainAndJoin");
  var secret=Text("AdministratorSecretFile");WorkerBridgeSafe(secret);RequireAccess("owned-file",secret,"Read");
  var cs=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=PostgresPort,Database=target.PostgresDatabase,Username=Text("Administrator"),Password=Encoding.UTF8.GetString(WorkerV2Files.Read(secret,128)),Pooling=false,Timeout=5,CommandTimeout=component.Binding.Resources.IoSeconds};
  string destination=$"postgres://127.0.0.1:{PostgresPort}/{target.PostgresDatabase}/{Text("Administrator")}";
  RequireAccess("postgres-admin",destination,"Connect");await using var db=new NpgsqlConnection(cs.ConnectionString);await db.OpenAsync(token);
  await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);RequireAccess("postgres-admin",destination,"Read");
  await using(var cmd=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='15000ms'",db,tx))await cmd.ExecuteNonQueryAsync(token);
  string actualDatabase,actualPrincipal,actualSystem;long runtimeSessions;
  await using(var cmd=new NpgsqlCommand("SELECT current_database(),current_user,c.system_identifier::text,shobj_description(d.oid,'pg_database'),o.rolname FROM pg_control_system() c CROSS JOIN pg_database d JOIN pg_roles o ON o.oid=d.datdba WHERE d.datname=current_database()",db,tx))
  await using(var reader=await cmd.ExecuteReaderAsync(token)){
   if(!await reader.ReadAsync(token))throw new InvalidDataException("PRETRADE.OBSERVATION.IDENTITY_MISSING");
   actualDatabase=reader.GetString(0);actualPrincipal=reader.GetString(1);actualSystem=reader.GetString(2);
   var claim=receipts[(at.RunId,at.Generation)].Claim;
   var marker=JsonSerializer.Serialize(new{Instance=claim.InfrastructureInstance,RunId=claim.RunId,Generation=claim.Generation,TargetSha256=claim.TargetRegistrySha256});
   if(actualDatabase!=target.PostgresDatabase||actualPrincipal!=Text("Administrator")||actualSystem!=Text("PostgresSystemIdentifier")||reader.GetString(4)!=target.RuntimePrincipal||reader.IsDBNull(3)||reader.GetString(3)!=marker)throw new InvalidDataException("PRETRADE.OBSERVATION.FOREIGN_DATABASE");
  }
  await using(var cmd=new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename=@runtime",db,tx)){cmd.Parameters.AddWithValue("runtime",target.RuntimePrincipal);runtimeSessions=(long)(await cmd.ExecuteScalarAsync(token))!;}
  if(runtimeSessions!=0||WorkerV2Files.IsAlive(joinedChild))throw new InvalidDataException("PRETRADE.OBSERVATION.RUNTIME_WRITERS_NOT_JOINED");
  var names=new List<(string Schema,string Table)>();
  await using(var cmd=new NpgsqlCommand(FinancialPretradeDatabaseBounds.InventorySql,db,tx))
  await using(var reader=await cmd.ExecuteReaderAsync(token)){while(await reader.ReadAsync(token))names.Add((reader.GetString(0),reader.GetString(1)));}
  FinancialPretradeDatabaseBounds.RequireTableCount(names.Count);
  WorkerV2Files.Within(runtime,output);
  await using var observation=new FinancialDatabaseObservationWriter(output,new(at.RunId,at.Generation,actualDatabase,actualPrincipal,actualSystem,runtimeSessions,[]));
  static string Q(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
  foreach(var name in names){new ControllerEffectFence(store,lease).Require(at,"DrainAndJoin");observation.BeginTable(name.Schema,name.Table,token);
   await using var cmd=new NpgsqlCommand($"SELECT octet_length(to_jsonb(t)::text), CASE WHEN octet_length(to_jsonb(t)::text)<=4194304 THEN to_jsonb(t)::text END FROM {Q(name.Schema)}.{Q(name.Table)} t ORDER BY to_jsonb(t)::text LIMIT 32769",db,tx);
   await using var reader=await cmd.ExecuteReaderAsync(token);while(await reader.ReadAsync(token)){if(reader.IsDBNull(1))throw new InvalidDataException("PRETRADE.OBSERVATION.ROW_BYTE_BOUND");observation.WriteRow(reader.GetString(1),reader.GetInt32(0),token);}observation.EndTable(token);
  }
  return await observation.CompleteAfterCommitAsync(async ct=>{await tx.CommitAsync(ct);new ControllerEffectFence(store,lease).Require(at,"DrainAndJoin");if(WorkerV2Files.IsAlive(joinedChild))throw new InvalidDataException("PRETRADE.OBSERVATION.CHILD_REAPPEARED");},token);
 }
}
