using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ifm.SnapshotPresentationProjectionStaging;
using Ifm.SnapshotPresentationStreamNormalRoot;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationW04Resources
{
 readonly ConcurrentDictionary<(Guid,long),AttemptSupervisor> streamOwners=[];
 readonly ConcurrentDictionary<(Guid,long),RecordedProjectionLagOriginal> stagedOriginals=[];
 readonly ConcurrentDictionary<(Guid,long),bool> metadataImported=[],restored=[];
 sealed class Fenced(Action require):IRecordedProjectionStagingFence,IPresentationRecordedMetadataImportFence{public void Require()=>require();}
 void RequireRunningProjectionOwner(ControlAttemptAddress at)
 {
  if(!streamOwners.TryGetValue((at.RunId,at.Generation),out var owner))throw new InvalidDataException("PRESENTATION.STREAM.ORIGINAL_OWNER_REQUIRED");new PresentationRunningProjectionFence(store,lease,at,owner).Require();
 }
 NpgsqlConnectionStringBuilder MetadataAdmin(ControlAttemptAddress at)
 {
  var target=Plan(at).Validate();var secret=Text("AdministratorSecretFile");WorkerBridgeSafe(secret);RequireAccess("owned-file",secret,"Read");RequireAccess("postgres-admin",$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{Text("Administrator")}","Connect");RequireAccess("postgres-admin",$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{Text("Administrator")}","Write");
  return new(){Host="127.0.0.1",Port=15432,Database=target.PostgresDatabase,Username=Text("Administrator"),Password=Encoding.UTF8.GetString(WorkerV2Files.Read(secret,128)),Pooling=false,Timeout=5,CommandTimeout=component.Binding.Resources.IoSeconds};
 }
 public async Task ImportMetadataAndStageAsync(ControlAttemptAddress at,AttemptSupervisor owner,string protocol,string selectedEvaluation,string snapshotHash,CancellationToken token)
 {
  if(!streamOwners.TryAdd((at.RunId,at.Generation),owner)||owner.Identity.RunId!=at.RunId||owner.Identity.Generation!=at.Generation)throw new InvalidDataException("PRESENTATION.STREAM.EXACT_ONE_ORIGINAL_OWNER_REQUIRED");using var scope=Enter(Plan(at),"Prepare");void Fence(){owner.RequireAdmission();new ControllerEffectFence(store,lease).Require(at,"Prepare");}
  var metadata=WorkerV2Files.ReadJson<PresentationRecordedMetadata>(component.Presentation.RecordedMetadata.Path,1048576);var connection=MetadataAdmin(at);Fence();await using var db=new NpgsqlConnection(connection.ConnectionString);await db.OpenAsync(token);Fence();await using var tx=await db.BeginTransactionAsync(token);var sql=new PresentationControllerSqlTransaction(db,tx,owner.Profile.IoSeconds,Fence);var fence=new Fenced(Fence);
  var ddl=PresentationRecordedMetadataSchema.ReadNormalStatements();foreach(var statement in ddl)await sql.ExecuteAsync(statement,[],token);
  var actual=await PresentationRecordedMetadataImport.ImportAsync(sql,fence,metadata,component.Presentation.DefinitionBySymbol,token);var original=await RecordedProjectionLag.StageAsync(sql,fence,selectedEvaluation,5,snapshotHash,token);
  var role=new NpgsqlCommandBuilder().QuoteIdentifier(Plan(at).Validate().RuntimePrincipal);await sql.ExecuteAsync($"GRANT USAGE ON SCHEMA securities TO {role};GRANT SELECT ON securities.futures_contract,securities.futures_contract_by_symbol TO {role}",[],token);Fence();WorkerV2Files.WriteImmutable(Path.Combine(protocol,"actual-projection-lag-original.json"),original);Fence();await tx.CommitAsync(token);Fence();
  stagedOriginals[(at.RunId,at.Generation)]=original;metadataImported[(at.RunId,at.Generation)]=true;
  WorkerV2Files.WriteImmutable(Path.Combine(protocol,"actual-recorded-metadata-import.json"),new{Contract="RecordedPresentationMetadataImport.v1",Actual=actual,OriginalNormalDdl=ddl,StrategyEvaluated=false,FinancialPermission=false});WorkerV2Files.WriteImmutable(Path.Combine(protocol,"actual-projection-lag-original.json"),original);
 }
 public async Task RestoreAfterActualPartialAsync(ControlAttemptAddress at,string protocol,WorkerPinnedFile actualNativePartial,CancellationToken token)
 {
  if(restored.ContainsKey((at.RunId,at.Generation)))return;if(!stagedOriginals.TryGetValue((at.RunId,at.Generation),out var original))throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_STAGED_ORIGINAL_REQUIRED");WorkerV2Files.Within(Path.Combine(protocol,"native-output"),actualNativePartial.Path);if(actualNativePartial.Bytes is <1 or >1048576)throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_PARTIAL_BYTE_BOUND");var actualBytes=WorkerV2Files.Read(actualNativePartial.Path,1048576);if(actualBytes.Length!=actualNativePartial.Bytes||WorkerV2Files.Hash(actualBytes)!=actualNativePartial.Sha256)throw new InvalidDataException("PRESENTATION.STREAM.EXACT_PARTIAL_PIN_REQUIRED");WorkerV2Files.RejectDuplicateProperties(actualBytes);using(var actual=JsonDocument.Parse(actualBytes)){if(!ObservedActualPartial(actual.RootElement,original))throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_PARTIAL_DETAIL_REQUIRED");RequireObservedOriginalSubjects(actual.RootElement,WorkerV2Files.ReadJson<PresentationRecordedMetadata>(component.Presentation.RecordedMetadata.Path,1048576));}using var scope=Enter(Plan(at),"PresentationRestore");void Fence()=>RequireRunningProjectionOwner(at);Fence();var connection=MetadataAdmin(at);
  await using var db=new NpgsqlConnection(connection.ConnectionString);await db.OpenAsync(token);Fence();await using var tx=await db.BeginTransactionAsync(token);var sql=new PresentationControllerSqlTransaction(db,tx,component.Binding.Resources.IoSeconds,Fence);await RecordedProjectionLag.RestoreAsync(sql,new Fenced(Fence),original,token);Fence();await tx.CommitAsync(token);Fence();restored[(at.RunId,at.Generation)]=true;
  WorkerV2Files.WriteImmutable(Path.Combine(protocol,"actual-projection-original-restored.json"),new{Contract="RecordedProjectionOriginalRestored.v1",ActualNativePartial=actualNativePartial,original.EvaluationId,original.SnapshotHash,OriginalRowsRestored=true,StrategyEvaluated=false,FinancialPermission=false});
 }
 internal static bool ObservedActualPartial(JsonElement value,RecordedProjectionLagOriginal original)
 {
  if(!value.TryGetProperty("snapshotEvaluations",out var rows)||rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()!=4||!value.TryGetProperty("snapshotDetail",out var detail)||detail.ValueKind!=JsonValueKind.Object)return false;
  var selected=rows.EnumerateArray().Where(r=>r.GetProperty("evaluationId").GetString()==original.EvaluationId).ToArray();if(selected.Length!=1)return false;
  bool Partial(JsonElement row)=>row.GetProperty("evaluationId").GetString()==original.EvaluationId&&row.GetProperty("snapshotHash").GetString()==original.SnapshotHash&&!row.GetProperty("recording").GetProperty("finalizationObserved").GetBoolean()&&row.GetProperty("financial").GetProperty("actualReceiptCount").GetInt32()==0&&row.GetProperty("operators").EnumerateArray().Count(o=>o.GetProperty("decisionId").ValueKind==JsonValueKind.String)==4;
  return Partial(selected[0])&&Partial(detail);
 }
 internal static void RequireObservedOriginalSubjects(JsonElement value,PresentationRecordedMetadata metadata)
 {
  metadata.Require();var bytes=WorkerV2Files.Read(metadata.ActualSnapshotSource.Path,33554432);if(bytes.Length!=metadata.ActualSnapshotSource.Bytes||WorkerV2Files.Hash(bytes)!=metadata.ActualSnapshotSource.Sha256)throw new InvalidDataException("PRESENTATION.STREAM.SOURCE_SUBJECT_PIN_CHANGED");using var source=JsonDocument.Parse(bytes);var expected=source.RootElement.GetProperty("snapshots").EnumerateArray().ToDictionary(s=>s.GetProperty("identity").GetProperty("evaluationId").GetString()!,s=>s.GetProperty("snapshotHash").GetString()!,StringComparer.Ordinal);var rows=value.GetProperty("snapshotEvaluations").EnumerateArray().ToArray();
  if(expected.Count!=4||rows.Length!=4||rows.Select(r=>r.GetProperty("evaluationId").GetString()).Distinct(StringComparer.Ordinal).Count()!=4||rows.Any(r=>!expected.TryGetValue(r.GetProperty("evaluationId").GetString()!,out var hash)||r.GetProperty("snapshotHash").GetString()!=hash||r.GetProperty("contract").GetString()!=metadata.Contract||r.GetProperty("valueDate").GetString()!=metadata.ValueDate.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)||r.GetProperty("originalSignalTime").GetProperty("exactNanoseconds").GetString()!=metadata.OriginalNanoseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)))throw new InvalidDataException("PRESENTATION.STREAM.OBSERVED_SUBJECT_HASH_OR_ORIGINAL_TIME_CONFLICT");
 }
 public async Task<bool> RestoreWhenActualPartialObservedAsync(ControlAttemptAddress at,string protocol,CancellationToken token)
 {
  if(restored.ContainsKey((at.RunId,at.Generation)))return true;if(!stagedOriginals.TryGetValue((at.RunId,at.Generation),out var original))throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_STAGED_ORIGINAL_REQUIRED");RequireRunningProjectionOwner(at);var native=Path.Combine(protocol,"native-output");if(!Directory.Exists(native))return false;WorkerV2Files.RequireSafePath(native);
  var files=Directory.GetFiles(native,"actual-normal-stream-*.json");if(files.Length>16)throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_PARTIAL_ROSTER_BOUND");foreach(var file in files.Order(StringComparer.Ordinal)){if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),"^actual-normal-stream-(0[1-9]|1[0-6])\\.json$"))throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_PARTIAL_NAME_BOUND");var bytes=WorkerV2Files.Read(file,1048576);WorkerV2Files.RejectDuplicateProperties(bytes);using var snapshot=JsonDocument.Parse(bytes);if(!ObservedActualPartial(snapshot.RootElement,original))continue;var pin=new WorkerPinnedFile(file,bytes.Length,WorkerV2Files.Hash(bytes));var owner=streamOwners[(at.RunId,at.Generation)];await owner.RunIoAsync(async ct=>{await RestoreAfterActualPartialAsync(at,protocol,pin,ct);return true;},token);return true;}return false;
 }
}
