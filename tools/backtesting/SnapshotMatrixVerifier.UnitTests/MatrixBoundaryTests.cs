using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotMatrixVerifier;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier.UnitTests;
public sealed class MatrixBoundaryTests
{
 [Theory][InlineData(1793822400000000000L,null,"1793822400000000000",true)][InlineData(1793822400000000001L,null,"1793822400000000000",false)][InlineData(1793822401000000001L,"1793822401000000000","1793825100000000000",true)][InlineData(1793822401000000000L,"1793822401000000000","1793825100000000000",false)][InlineData(1793825100000000001L,"1793822401000000000","1793825100000000000",false)]
 public void OriginalWindowUpperBoundAndStrictAfterCaptureAreEnforced(long actual,string? lower,string upper,bool accepted){var errors=new List<string>();MatrixBoundaryVerifier.VerifyValidity(actual,lower,upper,(yes,code)=>{if(!yes)errors.Add(code);});Assert.Equal(accepted,errors.Count==0);}
 static EsDailyStrategySnapshot Original()=>JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"afbear-consumed-case.json")),EsDailySnapshotJson.CreateOptions())!.Snapshots.First(s=>s.Identity.StrategyCode==EsDailyStrategyCode.AfternoonBearExtension);
 [Theory][InlineData("exact")][InlineData("wrongWindow")][InlineData("reconstructedEvent")]
 public void CrossWindowOriginalFactsCannotBeReplacedByCurrentWindowOrLaterEvent(string fault)
 {
  var snapshot=Original();var errors=new List<string>();MatrixBoundaryVerifier.VerifyOriginal(snapshot,fault=="wrongWindow"?"AfternoonBearExtension.1":"AfternoonBearExtension.0",fault=="reconstructedEvent"?"1793822400000000000":"1793822399000000000",(yes,code)=>{if(!yes)errors.Add(code);});Assert.Equal(fault=="exact",errors.Count==0);
 }
 static (JsonObject Receipt,WorkerPinnedFile Pin) Source()
 {
  var r=JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"afbear-source-receipt.json")))!.AsObject();var f=r["Files"]!.AsArray().OfType<JsonObject>().Single(x=>x["Path"]!.GetValue<string>()=="CrossWindowConsumed\\case.json");return(r,new(Path.Combine(r["Root"]!.GetValue<string>(),f["Path"]!.GetValue<string>()),f["Bytes"]!.GetValue<long>(),f["Sha256"]!.GetValue<string>()));
 }
 [Fact] public void OriginalSealedSourceCasePinIsRequired(){var s=Source();MatrixBoundaryVerifier.RequireSourcePins(s.Receipt,[s.Pin]);}
 [Theory][InlineData("hash")][InlineData("size")][InlineData("scope")]
 public void ChangedHashLengthOrForeignScopeCannotReuseSourceReceipt(string fault){var s=Source();var pin=fault switch{"hash"=>s.Pin with{Sha256=new string('f',64)},"size"=>s.Pin with{Bytes=s.Pin.Bytes+1},_=>s.Pin with{Path=Path.Combine(Path.GetDirectoryName(s.Pin.Path)!,"not-original.json")}};Assert.Throws<InvalidDataException>(()=>MatrixBoundaryVerifier.RequireSourcePins(s.Receipt,[pin]));}
}
