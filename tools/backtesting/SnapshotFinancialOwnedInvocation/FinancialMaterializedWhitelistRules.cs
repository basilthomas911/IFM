using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Closed runtime identity/publication reference delta. No decision fields or availability tags are mutable.</summary>
public static class FinancialMaterializedWhitelistRules
{
 static readonly HashSet<string> Allowed=new(StringComparer.Ordinal){
 "/identity/namespace","/identity/evaluationScopeId","/identity/originalTriggerId","/identity/evaluationId","/identity/snapshotId","/identity/groupId","/identity/builderVersion","/snapshotHash",
 "/observationCut/value/sourceEpoch/value","/observationCut/value/sourceOrdinal/value/exactText",
 "/configuration/value/bundleId/value","/configuration/value/contentSha256/value",
 "/configuration/value/effectiveStartNs/value/exactText","/configuration/value/effectiveEndNs/value/exactText",
 "/catalog/value/deploymentId/value","/catalog/value/capabilitySha256/value",
 "/financialObservation/value/accountId/value",
 "/provenance/value/sourceModelId/value","/provenance/value/sourceModelVersion/value","/provenance/value/derivationId/value"};
 public static IReadOnlyList<string> Require(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after)
 {
  FinancialMaterializedProtectionReferences.Require(before,after);FinancialMaterializedCalculationScope.Require(before,after);
  var l=JsonSerializer.SerializeToElement(before,EsDailySnapshotJson.CreateOptions());var r=JsonSerializer.SerializeToElement(after,EsDailySnapshotJson.CreateOptions());var changes=new List<string>();
  void Walk(JsonElement a,JsonElement b,string path){
   if(a.ValueKind!=b.ValueKind)throw new InvalidDataException("FINANCIAL.MATERIALIZED.AVAILABILITY_TYPE_OR_STRUCTURE_CHANGED:"+path);
   if(a.ValueKind==JsonValueKind.Object){var ap=a.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value,StringComparer.Ordinal);var bp=b.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value,StringComparer.Ordinal);if(!ap.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(bp.Keys))throw new InvalidDataException("FINANCIAL.MATERIALIZED.OBJECT_ROSTER_CHANGED:"+path);foreach(var p in ap)Walk(p.Value,bp[p.Key],path+"/"+p.Key.Replace("~","~0").Replace("/","~1"));}
   else if(a.ValueKind==JsonValueKind.Array){if(a.GetArrayLength()!=b.GetArrayLength())throw new InvalidDataException("FINANCIAL.MATERIALIZED.ARRAY_ROSTER_CHANGED:"+path);for(var i=0;i<a.GetArrayLength();i++)Walk(a[i],b[i],path+"/"+i);}
   else if(a.GetRawText()!=b.GetRawText()){
    if(!(Allowed.Contains(path)||path==FinancialMaterializedCalculationScope.Path||FinancialMaterializedProtectionReferences.ReferenceFields.Any(field=>path=="/extensions/ES.Daily.ResolvedProtectionConstruction.v1/value/"+field+"/value"))||a.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(b.GetString()))throw new InvalidDataException("FINANCIAL.MATERIALIZED.UNLISTED_INPUT_CHANGE:"+path);
    changes.Add(path);
   }
  }
  Walk(l,r,"");return changes;
 }
}

