using Ifm.SnapshotNormalQualification;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationW04Resources
{
 public async Task<PrivateSnapshotObservationResult> InspectAsync(ControlAttemptAddress at,string effect,EsDailySnapshotCase expected,EsDailyCanonicalLimits limits,CancellationToken token)
 {
  var plan=Plan(at);using var scope=Enter(plan,effect);var authenticated=backend.GetOwnedObservationScope(plan,()=>new ControllerEffectFence(store,lease).Require(at,effect));
  if(authenticated.RunId!=at.RunId||authenticated.Generation!=at.Generation)throw new InvalidDataException("PRESENTATION.OBSERVER.ACTUAL_ORIGINAL_RESOURCE_SCOPE");
  var target=plan.Validate();var secretPath=Text("AdministratorSecretFile");WorkerBridgeSafe(secretPath);RequireAccess("owned-file",secretPath,"Read");
  var connection=PresentationObservationCredentials.Create(target.PostgresDatabase,target.RuntimePrincipal,Text("Administrator"),Encoding.UTF8.GetString(WorkerV2Files.Read(secretPath,128)),component.Binding.Resources.IoSeconds);
  var destination=$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{Text("Administrator")}";
  RequireAccess("postgres-admin",destination,"Connect");RequireAccess("postgres-admin",destination,"Read");
  new ControllerEffectFence(store,lease).Require(at,effect);
  await using(var db=new NpgsqlConnection(connection.ConnectionString)){
   await db.OpenAsync(token);new ControllerEffectFence(store,lease).Require(at,effect);
   await using var q=new NpgsqlCommand(PresentationObservationSql.IdentityAndSequences,db);q.Parameters.AddWithValue("runtime",target.RuntimePrincipal);
   await using var row=await q.ExecuteReaderAsync(token);if(!await row.ReadAsync(token)||row.GetString(0)!=Text("Administrator")||row.GetString(1)!=target.PostgresDatabase||row.GetString(2)!="on"||row.GetString(3)!=Text("PostgresSystemIdentifier"))throw new InvalidDataException("PRESENTATION.OBSERVER.ACTUAL_ADMIN_READONLY_IDENTITY");
   if(row.GetInt64(5)!=0)throw new InvalidDataException("PRESENTATION.OBSERVER.RUNTIME_SEQUENCE_AUTHORITY_FORBIDDEN");
   lock(observerEvidence){if(observerEvidence.Count>=32)throw new InvalidDataException("PRESENTATION.OBSERVER.RECEIPT_BOUND");observerEvidence.Add(new{at.RunId,at.Generation,Effect=effect,ActualUser=row.GetString(0),ActualDatabase=row.GetString(1),DefaultTransactionReadOnly=row.GetString(2),SystemIdentifier=row.GetString(3),RuntimePrincipalUnchanged=target.RuntimePrincipal,Pooling=false,SequenceCount=row.GetInt64(4),RuntimeSequencePrivilegeCount=row.GetInt64(5)});}
  }
  new ControllerEffectFence(store,lease).Require(at,effect);
  var result=await PresentationRecordedObservation.InspectAsync(connection.ConnectionString,expected,limits,new(10000,100000,67108864,TimeSpan.FromSeconds(component.Binding.Resources.IoSeconds)),token,WorkerV2Files.ReadJson<Ifm.SnapshotPresentationStreamNormalRoot.PresentationRecordedMetadata>(component.Presentation.RecordedMetadata.Path,1048576),component.Presentation.DefinitionBySymbol,metadataImported.ContainsKey((at.RunId,at.Generation)));
  PresentationObservedDatabaseIdentity.Require(result,receipts[(at.RunId,at.Generation)].Claim);
  new ControllerEffectFence(store,lease).Require(at,effect);return result;
 }
 readonly List<object> observerEvidence=[];
 public object[] ControllerObserverEvidence{get{lock(observerEvidence)return observerEvidence.ToArray();}}
}
