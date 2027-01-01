using System.Text;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
/// <summary>Bounded technical wire entry; never economic completeness or eligibility admission.</summary>
public static class EsDailySnapshotWire
{
 public static EsDailyStrategySnapshot Deserialize(ReadOnlyMemory<byte> utf8,EsDailyCanonicalLimits limits)
 {
  Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("SnapshotWire.Deserialize");
  if(utf8.Length>limits.MaxBytes)throw new JsonException("Snapshot byte limit exceeded.");
  _=new UTF8Encoding(false,true).GetString(utf8.Span);
  using var document=JsonDocument.Parse(utf8,new JsonDocumentOptions{MaxDepth=limits.MaxDepth});
  CheckKeys(document.RootElement,limits);
  var schema=document.RootElement.GetProperty("identity").GetProperty("schema");
  foreach(var key in new[]{"name","major","minor","encodingVersion"})if(!schema.TryGetProperty(key,out _))throw new JsonException("Explicit schema/version fields required.");
  _=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(document.RootElement),limits);
  var snapshot=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(document.RootElement,EsDailySnapshotJson.CreateOptions())??throw new JsonException("Null snapshot.");
  Validate(snapshot,limits);
  if(snapshot.SnapshotHash is not null&&snapshot.SnapshotHash!=Hash(snapshot,limits))throw new JsonException("Snapshot content hash conflict.");return snapshot;
 }
 public static string Hash(EsDailyStrategySnapshot snapshot,EsDailyCanonicalLimits limits){Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("SnapshotWire.Hash");return EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(snapshot),limits);}
 public static byte[] Serialize(EsDailyStrategySnapshot snapshot,EsDailyCanonicalLimits limits)
 {
  Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("SnapshotWire.Serialize");
  Validate(snapshot,limits);var hash=Hash(snapshot,limits);
  if(snapshot.SnapshotHash is not null&&snapshot.SnapshotHash!=hash)throw new JsonException("Snapshot content hash conflict.");
  var bytes=JsonSerializer.SerializeToUtf8Bytes(snapshot with{SnapshotHash=hash},EsDailySnapshotJson.CreateOptions());
  if(bytes.Length>limits.MaxBytes)throw new JsonException("Snapshot byte limit exceeded.");return bytes;
 }
 static void Validate(EsDailyStrategySnapshot snapshot,EsDailyCanonicalLimits limits)
 {
  var errors=EsDailyContractStructure.ValidateSnapshot(snapshot,limits);if(!errors.IsEmpty)throw new JsonException(string.Join(";",errors));
  var id=snapshot.Identity;var strategy=id.StrategyCode.ToString();
  if(id.EvaluationId!=EsDailyCanonicalIdentity.EvaluationId(id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,strategy,limits)||id.SnapshotId!=EsDailyCanonicalIdentity.SnapshotId(id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,strategy,limits)||id.GroupId!=EsDailyCanonicalIdentity.GroupId(id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,limits))throw new JsonException("Derived technical identity conflict.");
 }
 static void CheckKeys(JsonElement value,EsDailyCanonicalLimits limits)
 {
  if(value.ValueKind==JsonValueKind.Object){var keys=new HashSet<string>(StringComparer.Ordinal);foreach(var property in value.EnumerateObject()){if(!keys.Add(property.Name))throw new JsonException("Duplicate JSON property.");if(keys.Count>limits.MaxCollectionCount)throw new JsonException("Map count limit exceeded.");CheckKeys(property.Value,limits);}}
  else if(value.ValueKind==JsonValueKind.Array){if(value.GetArrayLength()>limits.MaxCollectionCount)throw new JsonException("List count limit exceeded.");foreach(var item in value.EnumerateArray())CheckKeys(item,limits);}
 }
}
