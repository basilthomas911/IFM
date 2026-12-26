using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.ResearchAuditOffline;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace Ifm.ResearchAuditOfflineTests;
/// <summary>Controlled audit-shaped data only; no evaluator, DB or persisted-source claim.</summary>
public sealed class AnchorTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static (JsonObject Observation,EsDailyHistoricalAuditReadback Readback,EsDailySnapshotCase Case) Data()
 {
  var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../.artifacts/sp15/nov3-shared-source-component-v2/case-bundle/case.json"));var authored=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(root),Json)!;var rows=ImmutableArray.CreateBuilder<EsDailyHistoricalRecordedDecision>();var source=new JsonArray();
  foreach(var snapshot in authored.Snapshots)foreach(var stage in Enum.GetValues<EsDailyOperator>())
  {
   var result=new EsDailyOperatorResult{DecisionId=Guid.NewGuid().ToString("D"),Identity=snapshot.Identity,SnapshotHash=snapshot.SnapshotHash,Operator=stage,EvaluatorVersion="ControlledNoEvaluation",ReasonCode="CONTROLLED",Explanation="Not an actual strategy evaluation"};var id=Guid.NewGuid();var payload=JsonSerializer.Serialize(new EsDailyStrategyPipelineDecisionRecorded(new("EsDailyStrategyPipelineDecisionRecorded"),id.ToString("D"),snapshot,result,null),Json);var hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));var resultHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,Json)),Limits);
   source.Add(new JsonObject{["eventId"]=id,["revision"]=1,["stream"]="Controlled",["payloadSha256"]=hash,["payloadJson"]=payload});rows.Add(new(result,new(){EventId=EsDailyField<string>.Present(id.ToString("D")),StreamId=EsDailyField<string>.Present("Controlled"),StreamRevision=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"revision","Controlled",ExactText:"1")),PayloadSha256=EsDailyField<string>.Present(hash)},snapshot,resultHash,hash));
  }
  var observation=new JsonObject{["version"]=1,["caseId"]=authored.CaseId,["state"]="Complete",["readOnly"]=true,["observedAllTables"]=true,["isolation"]="RepeatableRead",["auditSourceComplete"]=true,["readModelsComplete"]=true,["noFinancialMutation"]=true,["hasFinancialEffects"]=false,["hasUnclassifiedRows"]=false,["sourceEvents"]=source};
  return(observation,new(1,"EsDailyHistoricalAuditReadback.v1",Guid.NewGuid(),1,authored.Snapshots[0].Identity.GroupId,new('a',64),new('a',64),new('a',64),"Controlled","Controlled",new(),rows.ToImmutable(),[]),authored);
 }
 static JsonElement Element(JsonObject o)=>JsonSerializer.SerializeToElement(o);
 [Fact]public void ExactControlledOriginalAssociationsAreAccepted(){var (o,r,c)=Data();OfflineAuditAnchor.Require(Element(o),r,c,Limits);}
 [Theory][InlineData("state")][InlineData("noFinancialMutation")][InlineData("observedAllTables")][InlineData("isolation")][InlineData("caseId")]
 public void IncompleteOrWrongScopeNeverQualifies(string field){var(o,r,c)=Data();o[field]=field is "state" or "isolation" or "caseId"?JsonValue.Create("Wrong"):JsonValue.Create(false);Assert.Throws<InvalidDataException>(()=>OfflineAuditAnchor.Require(Element(o),r,c,Limits));}
 [Theory][InlineData("eventId")][InlineData("revision")][InlineData("stream")][InlineData("payloadSha256")][InlineData("payloadJson")]
 public void OriginalEventIdentityHashAndPayloadAreBound(string field){var(o,r,c)=Data();var row=(JsonObject)((JsonArray)o["sourceEvents"]!)[0]!;row[field]=field=="eventId"?JsonValue.Create(Guid.NewGuid()):field=="revision"?JsonValue.Create(2):JsonValue.Create("wrong");Assert.Throws<InvalidDataException>(()=>OfflineAuditAnchor.Require(Element(o),r,c,Limits));}
 [Fact]public void MissingOrConflictingReadbackStaysUnavailable(){var(o,r,c)=Data();Assert.Throws<InvalidDataException>(()=>OfflineAuditAnchor.Require(Element(o),r with{MissingOrConflictingEvidence=["missing actual source"]},c,Limits));Assert.Throws<InvalidDataException>(()=>OfflineAuditAnchor.Require(Element(o),r with{RecordedDecisions=r.RecordedDecisions.RemoveAt(0)},c,Limits));}
}
