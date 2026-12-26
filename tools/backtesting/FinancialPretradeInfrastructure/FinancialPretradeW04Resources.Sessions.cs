using Ifm.SnapshotNormalQualification;
using System.Text;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed partial class FinancialPretradeW04Resources
{
 public async Task RequireNoRuntimeSessionsAsync(ControlAttemptAddress at,string effect,CancellationToken token)
 {
  var plan=Plan(at);var target=plan.Validate();using var scope=Enter(plan,effect);var secret=Text("AdministratorSecretFile");WorkerBridgeSafe(secret);
  var connection=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=PostgresPort,Database="postgres",Username=Text("Administrator"),Password=Encoding.UTF8.GetString(WorkerV2Files.Read(secret,128)),Pooling=false,Timeout=5,CommandTimeout=component.Binding.Resources.IoSeconds};
  for(var i=0;i<256;i++)
  {
   new ControllerEffectFence(store,lease).Require(at,effect);RequireAccess("postgres-admin",$"postgres://127.0.0.1:{PostgresPort}/postgres/{Text("Administrator")}","Read");
   await using var db=new NpgsqlConnection(connection.ConnectionString);await db.OpenAsync(token);await using var query=new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname=@db AND usename=@role",db);query.Parameters.AddWithValue("db",target.PostgresDatabase);query.Parameters.AddWithValue("role",target.RuntimePrincipal);
   if((long)(await query.ExecuteScalarAsync(token))! ==0)return;
   await Task.Delay(25,token);
  }
  throw new InvalidDataException("NORMAL.OWNER.RUNTIME_SQL_WRITERS_NOT_GONE");
 }
}
