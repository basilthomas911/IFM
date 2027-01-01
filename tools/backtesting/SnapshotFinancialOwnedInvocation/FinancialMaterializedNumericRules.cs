using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public static class FinancialMaterializedNumericRules
{
 public static void RequireDecisionNumbersUnchanged(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after)
 {
  var left=Numbers(JsonSerializer.SerializeToElement(before,EsDailySnapshotJson.CreateOptions()));var right=Numbers(JsonSerializer.SerializeToElement(after,EsDailySnapshotJson.CreateOptions()));
  if(left.Count!=right.Count||left.Any(x=>!right.TryGetValue(x.Key,out var actual)||actual!=x.Value))throw new InvalidDataException("FINANCIAL.MATERIALIZED.DECISION_NUMERIC_INPUT_CHANGED");
 }
 static SortedDictionary<string,string> Numbers(JsonElement root)
 {
  var values=new SortedDictionary<string,string>(StringComparer.Ordinal);
  void Walk(JsonElement node,string path)
  {
   if(node.ValueKind==JsonValueKind.Object)
   {
    if(node.TryGetProperty("numericType",out _))
    {
     if(path is "/observationCut/value/sourceOrdinal/value" or "/observationCut/value/sourceEventLogId/value" or "/observationCut/value/sourceStreamRevision/value" or "/configuration/value/effectiveStartNs/value" or "/configuration/value/effectiveEndNs/value")return;
     values.Add(path,string.Join("|",node.EnumerateObject().Where(p=>p.Name!="source").OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>p.Name+":"+p.Value.GetRawText())));return;
    }
    foreach(var p in node.EnumerateObject())Walk(p.Value,path+"/"+p.Name);
   }
   else if(node.ValueKind==JsonValueKind.Array){var index=0;foreach(var child in node.EnumerateArray())Walk(child,path+"/"+(index++));}
  }
  Walk(root,"");return values;
 }
}

