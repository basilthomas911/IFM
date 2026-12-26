using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNormalQualification;
public sealed partial class NormalAuditW04Resources
{
 public async Task<PrivateSnapshotObservationResult> InspectAsync(ControlAttemptAddress at,string effect,EsDailySnapshotCase expected,EsDailyCanonicalLimits limits,CancellationToken token)
 {
  var plan=Plan(at);using var scope=Enter(plan,effect);var receipt=receipts[(at.RunId,at.Generation)];
  RequireAccess("owned-file",receipt.RuntimeSecretFile,"Read");var handles=await WorkerBridgeFiles.ReadAsync<JsonObject>(receipt.RuntimeSecretFile,token);var secretPath=handles["Postgres"]!.GetValue<string>();WorkerBridgeFiles.Owned(claims,secretPath);RequireAccess("owned-file",secretPath,"Read");var secret=Encoding.UTF8.GetString(WorkerV2Files.Read(secretPath,128));
  if(secret.Length!=64||!secret.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("NORMAL.OWNER.RUNTIME_SECRET");
  var target=plan.Validate();var connection=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database=target.PostgresDatabase,Username=target.RuntimePrincipal,Password=secret,Pooling=false,Timeout=5,CommandTimeout=component.Binding.Resources.IoSeconds};
  RequireAccess("postgres-runtime",$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{target.RuntimePrincipal}","Connect");
  RequireAccess("postgres-runtime",$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{target.RuntimePrincipal}","Read");
  return await PrivateSnapshotObservation.InspectAsync(connection.ConnectionString,expected,limits,new(10000,100000,67108864,TimeSpan.FromSeconds(component.Binding.Resources.IoSeconds)),token);
 }
}
