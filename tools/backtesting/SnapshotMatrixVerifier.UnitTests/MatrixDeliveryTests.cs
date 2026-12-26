using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotMatrixVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier.UnitTests;
public sealed class MatrixDeliveryTests
{
 static (EsDailySnapshotCase Case,MatrixExpected Expected) Input()
 {
  var c=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"case.json")),EsDailySnapshotJson.CreateOptions())!;c=c with{Scenario=[c.Scenario[0],c.Scenario[0] with{ItemId="DuplicateDelivery"}]};var id=((EsDailyCanonicalValue.String)c.Scenario[0].Input).Value;return(c,new("IFM.SP10.SnapshotMatrixExpected.v1","case",[new(id,[],new("",[],[],[],[]))],[],"Controlled expected only"));
 }
 static JsonObject Physical()=>JsonNode.Parse("{\"WorkflowGroupsCompleted\":1,\"DuplicateGroupsSuppressed\":1}")!.AsObject();
 static JsonObject Deliveries()=>JsonNode.Parse("{\"Version\":1,\"EvaluatedGroups\":1,\"DuplicateGroupsSuppressed\":1,\"DuplicateCreatesNoNewWorkflow\":true}")!.AsObject();
 [Fact] public void IdenticalDuplicateCountsSuppressionWithoutAnotherWorkflow(){var v=Input();var errors=new List<string>();MatrixVerifier.VerifyDeliveries(v.Case,v.Expected,Physical(),Deliveries(),(yes,code)=>{if(!yes)errors.Add(code);});Assert.Empty(errors);}
 [Theory][InlineData("extraWorkflow")][InlineData("lostSuppression")][InlineData("claimedRedispatch")][InlineData("physicalMismatch")]
 public void DuplicateCannotProduceAdditionalSuccessOrDisappearFromProof(string fault)
 {
  var v=Input();var p=Physical();var d=Deliveries();switch(fault){case "extraWorkflow":d["EvaluatedGroups"]=2L;break;case "lostSuppression":d["DuplicateGroupsSuppressed"]=0L;break;case "claimedRedispatch":d["DuplicateCreatesNoNewWorkflow"]=false;break;default:p["WorkflowGroupsCompleted"]=2L;break;}var errors=new List<string>();MatrixVerifier.VerifyDeliveries(v.Case,v.Expected,p,d,(yes,code)=>{if(!yes)errors.Add(code);});Assert.NotEmpty(errors);
 }
}
