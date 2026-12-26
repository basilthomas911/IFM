using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class RequiredSourceCoverageTests
{
 static EsDailySnapshotCase Case()=>JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"case.json")),EsDailySnapshotJson.CreateOptions())!;
 static PrivateSnapshotSourceObservation Source(string schema)=>new(Guid.NewGuid(),"ActualSourceFixture","stream",1,1,schema,"hash","hash","{}");
 [Fact] public void AllDeclaredActualSourceEventsRequired(){var c=Case();var f=new List<string>();OpeningVerifier.VerifySourceCoverage(c,c.RequiredEvents.Select(Source).ToArray(),(yes,code)=>{if(!yes)f.Add(code);});Assert.Empty(f);}
 [Fact] public void EmbeddedGroupCannotReplaceDeclaredStandaloneSourceEvent(){var c=Case() with{RequiredEvents=["EsDailyStrategySelectionGroupResolved"]};var f=new List<string>();OpeningVerifier.VerifySourceCoverage(c,[Source("EsDailyStrategyPipelineDecisionRecorded")],(yes,code)=>{if(!yes)f.Add(code);});Assert.Contains("SOURCE.REQUIRED_EVENT.EsDailyStrategySelectionGroupResolved",f);}
 [Fact] public void MissingRequiredFinalizationCannotPass(){var c=Case();var f=new List<string>();OpeningVerifier.VerifySourceCoverage(c,c.RequiredEvents.Where(n=>n!="EsDailyStrategyEvaluationFinalized").Select(Source).ToArray(),(yes,code)=>{if(!yes)f.Add(code);});Assert.Contains("SOURCE.REQUIRED_EVENT.EsDailyStrategyEvaluationFinalized",f);}
}
