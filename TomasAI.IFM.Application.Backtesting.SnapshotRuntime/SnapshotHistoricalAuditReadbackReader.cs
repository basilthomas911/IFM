using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotHistoricalReadbackSubject(Guid RunId,long Generation,string ProfileSha256,string PackageSha256);
public sealed record SnapshotHistoricalReadbackEvidence(EsDailyHistoricalAuditReadback Readback,ImmutableArray<byte> Utf8,string Sha256);
public sealed record SnapshotHistoricalAuditQueryRow(string? EvaluationId,int Operator,string? DecisionId,string? SnapshotHash,string? ContentHash,string? ResultJson,
 Guid OriginEvent,string? OriginStream,long OriginRevision,string? EventPayloadHash,string? EventSchema,string? ProjectionState,byte[]? EventPayload){public string? SnapshotJson{get;init;}}
/// <summary>Actual repeatable-read audit observation only. Never authorizes strategy or financial work.</summary>
public sealed class SnapshotHistoricalAuditReadbackReader(SnapshotBoundPostgres source,AttemptSupervisor owner,SnapshotRuntimeProfileBinding binding,EsDailyCanonicalLimits limits)
{
 public const string Contract="EsDailyHistoricalAuditReadback.v1";
 public const string QueryOwner="SnapshotRuntime.SourceOwnedPostgres.v1";
 public async Task<SnapshotHistoricalReadbackEvidence> ReadAsync(SnapshotHistoricalResolvedGroup group,SnapshotHistoricalReadbackSubject subject,SnapshotPostgresIdentity actualSource,CancellationToken token=default)
 {
  if(subject.RunId!=owner.Identity.RunId||subject.Generation!=owner.Identity.Generation||subject.ProfileSha256!=binding.ManifestSha256||!Hash(subject.PackageSha256)||binding.Manifest.Profile!=EsDailyProfile.SnapshotWorkflowResearchComparison||binding.Capability.AllowFinancialCommit)throw new InvalidDataException("RESEARCH.AUDIT.OWNED_SUBJECT_REQUIRED");
  if(source.RunId!=subject.RunId||source.Generation!=subject.Generation||source.VerifiedIdentity is not{} verified||verified!=actualSource)throw new InvalidDataException("RESEARCH.AUDIT.ACTUAL_SOURCE_OWNER_ASSOCIATION");
  var sourceName=System.Text.RegularExpressions.Regex.Match(actualSource.Database,"^(ifm_snapshot_run_|ifm_backtest_)([0-9a-f]{32})$");
  var expectedPrincipal=sourceName.Success?(sourceName.Groups[1].Value=="ifm_backtest_"?"ifm_bt_rt_":"ifm_snapshot_role_")+sourceName.Groups[2].Value:"";
  if(!sourceName.Success||actualSource.Principal!=expectedPrincipal||actualSource.Superuser||actualSource.ReadOnlyServer||actualSource.ConnectionLimit!=owner.Profile.DatabaseConnections)throw new InvalidDataException("RESEARCH.AUDIT.VERIFIED_SOURCE_IDENTITY_REQUIRED");
  var rowBytes=checked((int)Math.Min(limits.MaxBytes,(owner.Profile.ResponseBytes-Math.Min(16384,owner.Profile.ResponseBytes/4))/63));if(rowBytes<1)throw new SupervisionException("RESEARCH.AUDIT.RESPONSE_BUDGET");
  var rows=await source.ExecuteReadOnlySnapshotAsync((tx,ct)=>tx.QueryAsync(Sql,[group.Input.GroupId,rowBytes],r=>new SnapshotHistoricalAuditQueryRow(S(r,0),r.GetInt32(1),S(r,2),S(r,3),S(r,4),S(r,5),r.GetGuid(6),S(r,7),r.GetInt64(8),S(r,9),S(r,10),S(r,11),r.IsDBNull(12)?null:(byte[])r.GetValue(12)){SnapshotJson=S(r,13)},ct,new(TimeSpan.FromSeconds(owner.Profile.IoSeconds))),token).ConfigureAwait(false);
  var queryId=Guid.NewGuid().ToString("D");var at=checked((owner.PhysicalTime.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);
  var actual=Decode(group,subject,actualSource,queryId,at,rows,limits);
  // Existing bounded writer enforces the real owner response budget; the intermediate JSON is bounded by the SQL row/field limits.
  var bytes=W10BoundedJson.Serialize(JsonSerializer.SerializeToElement(actual,EsDailySnapshotJson.CreateOptions()),owner.Profile.ResponseBytes,owner,"RESEARCH.AUDIT.SERIALIZED_RESPONSE_BOUND");return new(actual,bytes.ToImmutableArray(),Convert.ToHexStringLower(SHA256.HashData(bytes)));
 }
 static string? S(System.Data.Common.DbDataReader reader,int index)=>reader.IsDBNull(index)?null:reader.GetString(index);
 public static EsDailyHistoricalAuditReadback Decode(SnapshotHistoricalResolvedGroup group,SnapshotHistoricalReadbackSubject subject,SnapshotPostgresIdentity actualSource,
  string actualQueryReceiptId,long actualReadAtNs,IReadOnlyList<SnapshotHistoricalAuditQueryRow> rows,EsDailyCanonicalLimits limits)
 {
  if(rows.Count>21||string.IsNullOrWhiteSpace(actualQueryReceiptId)||actualReadAtNs<=0)throw new InvalidDataException("RESEARCH.AUDIT.QUERY_RECEIPT_OR_ROW_BOUND");
  var diagnostics=ImmutableArray.CreateBuilder<string>();var recorded=ImmutableArray.CreateBuilder<EsDailyHistoricalRecordedDecision>();var expected=group.Snapshots.ToDictionary(s=>s.Identity.EvaluationId,StringComparer.Ordinal);var seen=new HashSet<(string,EsDailyOperator)>();
  if(rows.Count>20)diagnostics.Add("RESEARCH.AUDIT.GROUP_ROW_LIMIT_EXCEEDED");
  for(var index=0;index<Math.Min(rows.Count,20);index++){
   var row=rows[index];try{
    if(row.EvaluationId is null||!expected.TryGetValue(row.EvaluationId,out var snapshot)||row.Operator is <1 or >5||row.OriginEvent==Guid.Empty||row.OriginRevision<=0||row.OriginStream!=EsDailyAuditEventFactory.StreamForGroup(group.Input.GroupId)||row.EventSchema!="EsDailyStrategyPipelineDecisionRecorded"||row.ProjectionState!="Projected"||row.ResultJson is null||row.EventPayload is null||!Hash(row.ContentHash)||!Hash(row.EventPayloadHash)||row.EventPayload.Length>limits.MaxBytes)throw new InvalidDataException();
    if(System.Text.Encoding.UTF8.GetByteCount(row.ResultJson)>limits.MaxBytes||Convert.ToHexStringLower(SHA256.HashData(row.EventPayload))!=row.EventPayloadHash)throw new InvalidDataException();
    using var resultDoc=JsonDocument.Parse(row.ResultJson,new JsonDocumentOptions{MaxDepth=limits.MaxDepth});var contentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(resultDoc.RootElement),limits);if(contentHash!=row.ContentHash)throw new InvalidDataException();
    WorkerV2Files.RejectDuplicateProperties(row.EventPayload);using var eventDoc=JsonDocument.Parse(row.EventPayload,new JsonDocumentOptions{MaxDepth=limits.MaxDepth});
    EsDailyOperatorResult result;EsDailyStrategySnapshot originalSnapshot;string eventId;
    if(eventDoc.RootElement.GetProperty("schema").GetProperty("major").GetInt32()==2){
     var compact=JsonSerializer.Deserialize<EsDailyStrategyCompactPipelineDecisionRecorded>(eventDoc.RootElement,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException();
     if(compact.Schema is not{Name:"EsDailyStrategyPipelineDecisionRecorded",Major:2,Minor:0,EncodingVersion:EsDailyCanonical.Version}||row.SnapshotJson is null||System.Text.Encoding.UTF8.GetByteCount(row.SnapshotJson)>limits.MaxBytes)throw new InvalidDataException();
     originalSnapshot=EsDailySnapshotWire.Deserialize(System.Text.Encoding.UTF8.GetBytes(row.SnapshotJson),limits);result=compact.Result;eventId=compact.EventId;
    }else{
     var legacy=JsonSerializer.Deserialize<EsDailyStrategyPipelineDecisionRecorded>(eventDoc.RootElement,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException();
     if(!EsDailyContractStructure.IsSupported(legacy.Schema,"EsDailyStrategyPipelineDecisionRecorded")||legacy.Snapshot is null)throw new InvalidDataException();
     originalSnapshot=legacy.Snapshot;result=legacy.Result;eventId=legacy.EventId;
    }
    if(result is null||eventId!=row.OriginEvent.ToString("D")||!EsDailyContractStructure.ValidateTerminalResult(result,limits).IsEmpty||result.Identity!=snapshot.Identity||result.SnapshotHash!=snapshot.SnapshotHash||result.DecisionId!=row.DecisionId||(int)result.Operator!=row.Operator||row.SnapshotHash!=snapshot.SnapshotHash||EsDailyCanonical.Hash(EsDailyCanonical.FromJson(eventDoc.RootElement.GetProperty("result")),limits)!=contentHash||originalSnapshot.Identity!=snapshot.Identity||originalSnapshot.SnapshotHash!=snapshot.SnapshotHash||EsDailySnapshotWire.Hash(originalSnapshot,limits)!=snapshot.SnapshotHash)throw new InvalidDataException();
    if(!seen.Add((result.Identity.EvaluationId,result.Operator)))throw new InvalidDataException();
    var receipt=new EsDailySourceReceipt{SourceId=Text(QueryOwner),SourceVersion=Text(Contract),EventId=Text(row.OriginEvent.ToString("D")),StreamId=Text(row.OriginStream),StreamRevision=Number(row.OriginRevision,"revision"),PayloadSha256=Text(row.EventPayloadHash!),ObservedNs=Number(actualReadAtNs,"nanoseconds"),AvailableNs=Number(actualReadAtNs,"nanoseconds"),ClockDomain=Text("UTC")};
    recorded.Add(new(result,receipt,originalSnapshot,contentHash,row.EventPayloadHash));
   }catch(Exception error)when(error is JsonException or InvalidDataException or ArgumentException or InvalidOperationException or OverflowException or FormatException or KeyNotFoundException){diagnostics.Add("RESEARCH.AUDIT.ROW_"+index.ToString(CultureInfo.InvariantCulture)+"_CONFLICT_OR_UNAVAILABLE:"+error.GetType().Name);}
  }
  foreach(var snapshot in group.Snapshots)foreach(var stage in Enum.GetValues<EsDailyOperator>())if(!seen.Contains((snapshot.Identity.EvaluationId,stage)))diagnostics.Add("RESEARCH.AUDIT.MISSING:"+snapshot.Identity.EvaluationId+":"+stage);
  var readReceipt=new EsDailySourceReceipt{SourceId=Text(actualSource.Database+"/"+actualSource.Principal),SourceVersion=Text("SnapshotBoundPostgres.ExecuteReadOnlySnapshotAsync.v1"),ObservedNs=Number(actualReadAtNs,"nanoseconds"),AvailableNs=Number(actualReadAtNs,"nanoseconds"),ClockDomain=Text("UTC")};
  return new(1,Contract,subject.RunId,subject.Generation,group.Input.GroupId,group.Input.ProducerDescriptorSha256,subject.ProfileSha256,subject.PackageSha256,QueryOwner,actualQueryReceiptId,readReceipt,recorded.ToImmutable(),diagnostics.ToImmutable());
 }
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Number(long value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,Contract,ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static bool Hash(string? value)=>value is{Length:64}&&value.All(Uri.IsHexDigit);
 internal const string Sql="""
 SELECT CASE WHEN octet_length(d.evaluation_id)<=128 THEN d.evaluation_id END,d.operator_ordinal,
 CASE WHEN octet_length(d.decision_id)<=128 THEN d.decision_id END,
 CASE WHEN octet_length(d.snapshot_hash)=64 THEN d.snapshot_hash END,
 CASE WHEN octet_length(d.content_hash)=64 THEN d.content_hash END,
 CASE WHEN octet_length(d.result_data::text)<=$2 THEN d.result_data::text END,
 d.origin_event,CASE WHEN octet_length(d.origin_stream)<=512 THEN d.origin_stream END,d.origin_revision,
 CASE WHEN octet_length(p.payload_hash)=64 THEN p.payload_hash END,
 CASE WHEN octet_length(p.schema_name)<=128 THEN p.schema_name END,
 CASE WHEN octet_length(p.projection_state)<=32 THEN p.projection_state END,
 CASE WHEN octet_length(p.payload_utf8)<=$2 THEN p.payload_utf8 END,
 CASE WHEN octet_length(s.snapshot_data::text)<=$2 THEN s.snapshot_data::text END
 FROM trade.es_daily_strategy_operator_decision d
 JOIN trade.es_daily_strategy_signal_state s ON s.evaluation_id=d.evaluation_id
 LEFT JOIN trade.es_daily_strategy_projection_event p ON p.event_identity=d.origin_event AND p.stream=d.origin_stream AND p.revision=d.origin_revision
 WHERE s.group_id=$1 ORDER BY d.evaluation_id,d.operator_ordinal LIMIT 21
 """;
}
