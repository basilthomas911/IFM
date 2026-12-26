using System.Text.Json.Nodes;
using Ifm.SnapshotMatrixVerifier;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class BoundaryReboundSourceTests
{
 static string Repo{get{for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(Directory.Exists(Path.Combine(d.FullName,"tools/backtesting")))return d.FullName;throw new InvalidDataException("REPO_REQUIRED");}}
 static string Root=>Path.Combine(Repo,".artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z/afbear3");
 static string Revised=>Path.Combine(Repo,".artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z/afbear3");
 static WorkerPinnedFile Pin(string p){var b=WorkerV2Files.Read(p,134217728);return new(p,b.Length,WorkerV2Files.Hash(b));}
 static void Check(string alias,string? badSource=null,string? badExpected=null,bool corruptOriginal=false,string? swap=null){var source=Pin(Path.Combine(Root,"source-receipt.json"));var receipt=JsonNode.Parse(WorkerV2Files.Read(source.Path,1048576))!.AsObject();if(corruptOriginal){var row=receipt["Files"]!.AsArray().OfType<JsonObject>().Single(r=>r["Path"]!.GetValue<string>().Replace('\\','/')==alias+"/expected.json");row["Sha256"]=new string('0',64);}var expected=Pin(Path.Combine(Revised,swap??alias,"expected.json"));MatrixBoundarySourceAdmission.Require(badSource is null?source:source with{Sha256=badSource},receipt,Pin(Path.Combine(Root,alias,"case.json")),badExpected is null?expected:expected with{Sha256=badExpected},Pin(Path.Combine(Root,"boundary-expected-fields.json")),Pin(Path.Combine(Root,alias,"coverage.json")));}
 [Theory][InlineData("SecondWindowPositive")][InlineData("CrossWindowConsumed")][InlineData("CrossWindowClosed")]public void ExactReviewedBoundaryAccepted(string alias)=>Check(alias);
 [Fact]public void UnknownSourceDenied()=>Assert.Throws<InvalidDataException>(()=>Check("SecondWindowPositive",badSource:new('0',64)));
 [Fact]public void UnknownExpectedDenied()=>Assert.Throws<InvalidDataException>(()=>Check("SecondWindowPositive",badExpected:new('0',64)));
 [Fact]public void ExpectedCannotSwapCases()=>Assert.Throws<InvalidDataException>(()=>Check("SecondWindowPositive",swap:"CrossWindowConsumed"));
 [Fact]public void OriginalExpectedStillSealed()=>Assert.Throws<InvalidDataException>(()=>Check("SecondWindowPositive",corruptOriginal:true));
 [Fact]public void OriginalSourceAdmissionPreserved(){var root=Path.Combine(Repo,".artifacts/sp10/afbear-window-supplement-v1/20261219T210428476438Z");var source=Pin(Path.Combine(root,"source-receipt.json"));Assert.Equal(MatrixBoundarySourceAdmission.OriginalSource,source.Sha256);var receipt=JsonNode.Parse(WorkerV2Files.Read(source.Path,1048576))!.AsObject();MatrixBoundarySourceAdmission.Require(source,receipt,Pin(Path.Combine(root,"CrossWindowConsumed/case.json")),Pin(Path.Combine(root,"CrossWindowConsumed/expected.json")),Pin(Path.Combine(root,"boundary-expected-fields.json")),Pin(Path.Combine(root,"CrossWindowConsumed/coverage.json")));}
 [Fact]public void PriceRequiresWholeIdentity()=>Assert.False(MatrixBoundarySourceAdmission.ReviewedPrice(new('0',64),"1e3b785bec1e6760e97fa38cc50e38b8173d89f130f229bd966e990c0c6b8bbe","fdb3af01f4718899df24f27cebaaf8705271f2239c8b700e7879d907eb541da9"));
}