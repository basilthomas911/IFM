using System.Text.Json.Nodes;
namespace Ifm.SnapshotPreparationController;
public static class PreparationResourcePolicy
{
 public static void RequireExactReduction(ReadOnlySpan<byte> original,ReadOnlySpan<byte> candidate)
 {
  var a=JsonNode.Parse(original)!.AsObject();var b=JsonNode.Parse(candidate)!.AsObject();
  if(a["limits"]?["databasePoolConnections"]?.GetValue<int>()!=64||b["limits"]?["databasePoolConnections"]?.GetValue<int>()!=64||b["profileId"]?.GetValue<string>()!="NormalPreparedHistoryComponent.Runtime.v1")throw new InvalidDataException("PREPARATION.EXACT_ORIGINAL_RESOURCE_ENVELOPE_REQUIRED");
  b["profileId"]=a["profileId"]!.DeepClone();b["limits"]!["databasePoolConnections"]=64;
  if(!JsonNode.DeepEquals(a,b))throw new InvalidDataException("PREPARATION.UNLISTED_RESOURCE_CHANGE");
 }
}
