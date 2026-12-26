using System.Text.Json.Nodes;
using Ifm.SnapshotOpeningVerifier;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class ControllerHeaderTests
{
 static JsonObject Genuine()=>JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"actual-controller-execution.json")))!.AsObject();
 static List<string> Check(JsonObject value){var errors=new List<string>();OpeningVerifier.VerifyControllerEvidence(value,(yes,code)=>{if(!yes)errors.Add(code);});return errors;}
 [Fact] public void GenuineActualCamelCaseControllerHeaderIsAccepted()=>Assert.Empty(Check(Genuine()));
 [Theory][InlineData("incomplete")][InlineData("financial")][InlineData("schema")][InlineData("pascalOnly")][InlineData("conflictingAlias")][InlineData("missingCompletion")]
 public void WrongOrConflictingHeaderCannotProveActualNonfinancialCompletion(string change)
 {
  var value=Genuine();switch(change){case "incomplete":value["executionCompleted"]=false;break;case "financial":value["financialLifecycleExecuted"]=true;break;case "schema":value["schema"]="Unknown";break;case "pascalOnly":value=new(){["Schema"]="IFM.SP10.OwnedSnapshotControllerExecution.v1",["ExecutionCompleted"]=true,["FinancialLifecycleExecuted"]=false};break;case "conflictingAlias":value["ExecutionCompleted"]=true;break;default:value.Remove("executionCompleted");break;}Assert.Contains("CONTROLLER.EXECUTION",Check(value));
 }
}
