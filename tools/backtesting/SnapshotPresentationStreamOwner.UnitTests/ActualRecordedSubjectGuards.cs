using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPresentationStreamNormalRoot;
using Ifm.SnapshotPresentationStreamOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class ActualRecordedSubjectGuards
{
 static PresentationRecordedMetadata Metadata()=>WorkerV2Files.ReadJson<PresentationRecordedMetadata>(Path.Combine(AppContext.BaseDirectory,"recorded-metadata.json"),1048576);
 static JsonObject Source(PresentationRecordedMetadata m)
 {
  using var actual=JsonDocument.Parse(WorkerV2Files.Read(m.ActualSnapshotSource.Path,33554432));var rows=new JsonArray();foreach(var s in actual.RootElement.GetProperty("snapshots").EnumerateArray())rows.Add(new JsonObject{{"evaluationId",s.GetProperty("identity").GetProperty("evaluationId").GetString()},{"snapshotHash",s.GetProperty("snapshotHash").GetString()},{"contract",m.Contract},{"valueDate",m.ValueDate.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)},{"originalSignalTime",new JsonObject{{"exactNanoseconds",m.OriginalNanoseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}});return new(){{"snapshotEvaluations",rows}};
 }
 static void Require(JsonObject v,PresentationRecordedMetadata m){using var d=JsonDocument.Parse(v.ToJsonString());PresentationW04Resources.RequireObservedOriginalSubjects(d.RootElement,m);}
 [Fact]public void All_four_exact_pinned_source_hashes_and_original_times_are_required_before_restore(){var m=Metadata();Require(Source(m),m);}
 [Theory][InlineData("hash")][InlineData("time")][InlineData("contract")][InlineData("duplicate")][InlineData("missing")]
 public void Changed_native_source_identity_never_admits_original_row_restoration(string fault){var m=Metadata();var v=Source(m);var rows=v["snapshotEvaluations"]!.AsArray();if(fault=="hash")rows[0]!["snapshotHash"]=new string('d',64);if(fault=="time")rows[0]!["originalSignalTime"]!["exactNanoseconds"]="1";if(fault=="contract")rows[0]!["contract"]="ES20270319";if(fault=="duplicate")rows[1]=rows[0]!.DeepClone();if(fault=="missing")rows.RemoveAt(3);Assert.Throws<InvalidDataException>(()=>Require(v,m));}
}
