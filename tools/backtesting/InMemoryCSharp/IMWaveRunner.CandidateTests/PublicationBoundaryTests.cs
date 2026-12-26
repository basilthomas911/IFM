using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ifm.InMemoryCSharp;
public sealed partial class PreparedWaveTests
{
 static InputPin AlterPublication(Action<JsonObject> change)
 {
  var original=Path.Combine(Work,"morning-bull-profit-publications-v2.json");
  var root=JsonNode.Parse(Pinned(original,"32c91172024ded914ee91b8651f21d3e4df896abf99a4e5e5c8ea14eef90dc60"))!.AsObject();change(root);
  var directory=Path.Combine(Work,"publication-fault-inputs");Directory.CreateDirectory(directory);var path=Path.Combine(directory,Guid.NewGuid().ToString("N")+".json");
  var bytes=System.Text.Encoding.UTF8.GetBytes(root.ToJsonString());File.WriteAllBytes(path,bytes);return new(path,Convert.ToHexStringLower(SHA256.HashData(bytes)),bytes.Length);
 }
 [Fact]public void Future_bar_is_not_visible_before_its_close_even_with_forged_early_availability()
 {
  var pin=AlterPublication(root=>{var row=root["cohorts"]![1]!;var bar=row["barEndNs"]!.GetValue<long>();row["availableNs"]=bar-1;row["publishedNs"]=bar-2;});
  Assert.Equal("IM.PUBLICATIONS.COHORT_ORDER",Assert.Throws<InvalidDataException>(()=>PreparedPublicationDataset.Load(pin,Context())).Message);
 }
 [Fact]public void Declared_context_observation_cannot_claim_another_original_source_cut()
 {
  var context=Context();var pin=AlterPublication(root=>{var row=root["feed"]![0]!;row["eventNs"]=row["eventNs"]!.GetValue<long>()+100;});
  var data=PreparedPublicationDataset.Load(pin,context);Assert.Equal("IM.PUBLICATIONS.ORIGINAL_CUT_MISMATCH",Assert.Throws<InvalidDataException>(()=>new PreparedWave(context,data)).Message);
 }
 [Fact]public void Current_cohort_lookup_obeys_available_cut_and_preserves_initial_original_metadata()
 {
  var context=Context();var pin=new InputPin(Path.Combine(Work,"morning-bull-profit-publications-v2.json"),"32c91172024ded914ee91b8651f21d3e4df896abf99a4e5e5c8ea14eef90dc60",51695);
  var data=PreparedPublicationDataset.Load(pin,context);var next=data.Document.Cohorts[1];var initial=data.CohortAt(next.AvailableNs-1)!;
  Assert.Equal(context.OpeningSnapshots[0].Market.Value!.CurrentIndicators.Value,initial);
  Assert.Equal(next.BarEndNs,PreparedWave.Integer(data.CohortAt(next.AvailableNs)!.BarEndNs));
  Assert.NotEqual(PreparedWave.Integer(initial.BarEndNs),next.BarEndNs);
  Assert.Equal(1793802599500000000,PreparedWave.Integer(initial.PublishedNs)); // Preserve original permitted metadata skew.
 }
}
