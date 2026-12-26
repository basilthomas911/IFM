using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace Ifm.ResearchAuditOffline;
public sealed record FilePin(string Path,long Bytes,string Sha256);
public sealed record OfflineInputs(string Schema,ResearchReadbackSubject Subject,FilePin ActualReadback,FilePin IndependentAdminObservation,FilePin Case,FilePin Assertions);
public static class OfflineAuditAnchor
{
 public static void Require(JsonElement observation,EsDailyHistoricalAuditReadback readback,EsDailySnapshotCase authored,EsDailyCanonicalLimits limits)
 {
  bool Yes(string p)=>observation.GetProperty(p).GetBoolean();
  if(observation.GetProperty("version").GetInt32()!=1||observation.GetProperty("caseId").GetString()!=authored.CaseId||observation.GetProperty("state").GetString()!="Complete"||!Yes("readOnly")||!Yes("observedAllTables")||observation.GetProperty("isolation").GetString()!="RepeatableRead"||!Yes("auditSourceComplete")||!Yes("readModelsComplete")||!Yes("noFinancialMutation")||Yes("hasFinancialEffects")||Yes("hasUnclassifiedRows"))throw new InvalidDataException("RESEARCH.OFFLINE.INDEPENDENT_SOURCE_NOT_COMPLETE");
  var source=observation.GetProperty("sourceEvents").EnumerateArray().ToDictionary(e=>e.GetProperty("eventId").GetGuid());
  if(readback.MissingOrConflictingEvidence.Length!=0||readback.RecordedDecisions.Length!=authored.Snapshots.Length*5||readback.RecordedDecisions.Select(r=>(r.Result.Identity.EvaluationId,r.Result.Operator)).Distinct().Count()!=readback.RecordedDecisions.Length)throw new InvalidDataException("RESEARCH.OFFLINE.ACTUAL_RECORD_SET_INCOMPLETE");
  foreach(var record in readback.RecordedDecisions)
  {
   var receipt=record.PersistedEventReceipt;var id=Guid.Parse(receipt.EventId.Value!);if(!source.TryGetValue(id,out var actual)||actual.GetProperty("revision").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture)!=receipt.StreamRevision.Value?.ExactText||actual.GetProperty("stream").GetString()!=receipt.StreamId.Value||actual.GetProperty("payloadSha256").GetString()!=record.EventPayloadSha256)throw new InvalidDataException("RESEARCH.OFFLINE.ORIGINAL_SOURCE_ASSOCIATION");
   var payload=actual.GetProperty("payloadJson").GetString()!;if(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)))!=record.EventPayloadSha256)throw new InvalidDataException("RESEARCH.OFFLINE.ORIGINAL_PAYLOAD_HASH");
   using var doc=JsonDocument.Parse(payload,new JsonDocumentOptions{MaxDepth=limits.MaxDepth});var committed=JsonSerializer.Deserialize<EsDailyStrategyPipelineDecisionRecorded>(doc.RootElement,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException();var snapshot=authored.Snapshots.Single(s=>s.Identity==record.Result.Identity);
   if(committed.EventId!=id.ToString("D")||committed.Snapshot.SnapshotHash!=snapshot.SnapshotHash||EsDailySnapshotWire.Hash(committed.Snapshot,limits)!=snapshot.SnapshotHash||EsDailyCanonical.Hash(EsDailyCanonical.FromJson(doc.RootElement.GetProperty("result")),limits)!=record.ResultContentSha256)throw new InvalidDataException("RESEARCH.OFFLINE.SOURCE_RESULT_OR_SNAPSHOT_CONFLICT");
  }
 }
}
public static class Program
{
 static byte[] Read(FilePin p,long max)
 {
  if(p.Bytes<1||p.Bytes>max||p.Sha256.Length!=64)throw new InvalidDataException("RESEARCH.OFFLINE.PIN_LIMIT");
  for(var at=Path.GetFullPath(p.Path);at is not null;at=Path.GetDirectoryName(at))if((File.GetAttributes(at)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("RESEARCH.OFFLINE.LINK");
  using var file=new FileStream(p.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(file.Length!=p.Bytes)throw new InvalidDataException("RESEARCH.OFFLINE.LENGTH");var bytes=new byte[checked((int)p.Bytes)];file.ReadExactly(bytes);if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=p.Sha256)throw new InvalidDataException("RESEARCH.OFFLINE.HASH");return bytes;
 }
 public static int Main(string[] args)
 {
  if(args.Length!=3)throw new ArgumentException("Expected pinned input-manifest path, SHA256, new report path.");
  var options=EsDailySnapshotJson.CreateOptions();var path=Path.GetFullPath(args[0]);var root=Read(new(path,new FileInfo(path).Length,args[1]),1048576);var input=JsonSerializer.Deserialize<OfflineInputs>(root,options)??throw new InvalidDataException();if(input.Schema!="SP15.ResearchOfflineInputs.v1")throw new InvalidDataException();
  var readback=JsonSerializer.Deserialize<EsDailyHistoricalAuditReadback>(Read(input.ActualReadback,4194304),options)??throw new InvalidDataException();var authored=JsonSerializer.Deserialize<EsDailySnapshotCase>(Read(input.Case,33554432),options)??throw new InvalidDataException();var assertions=JsonSerializer.Deserialize<ResearchAuditedFieldAssertion[]>(Read(input.Assertions,1048576),options)??throw new InvalidDataException();using var admin=JsonDocument.Parse(Read(input.IndependentAdminObservation,134217728),new JsonDocumentOptions{MaxDepth=128});var limits=new EsDailyCanonicalLimits(128,1048576,100000);
  OfflineAuditAnchor.Require(admin.RootElement,readback,authored,limits);var report=HistoricalAuditedAssertions.Compare(input.Subject,readback,assertions,limits);var result=new{Schema="SP15.ActualPreservedSourceComparison.v1",Inputs=input,SourceFieldComparison=report,IndependentAdminAnchored=true,LegacyStrategyExecutionPnlParity="NotQualifiedForScope: no complete original per-ITI decision trace",ObservedNativeAndFinancialParity=false,StrategyInvoked=false,DatabaseInvoked=false};var destination=Path.GetFullPath(args[2]);using var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None);JsonSerializer.Serialize(output,result,options);return report.Verdict==ResearchComparisonVerdict.ExactMatch?0:2;
 }
}
