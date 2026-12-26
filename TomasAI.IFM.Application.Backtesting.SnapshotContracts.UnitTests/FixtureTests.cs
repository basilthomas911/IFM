using System.Text.Json;
using System.Text;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FixtureTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 [Fact] public void AuthoredOpeningSnapshotsMatchIndependentBytesAndDtoPersistence()
 {
  using var group=Load("morning-bull-profit.opening-group.json");
  using var vectors=Load("opening-payload-vectors.json");
  var options=EsDailySnapshotJson.CreateOptions();
  foreach(var raw in group.RootElement.GetProperty("snapshots").EnumerateArray()) {
   var strategy=raw.GetProperty("identity").GetProperty("strategyCode").GetString();
   var vector=vectors.RootElement.GetProperty("vectors").EnumerateArray().Single(v=>v.GetProperty("strategyCode").GetString()==strategy);
   var authored=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(raw,true),Limits);
   Assert.Equal(vector.GetProperty("expectedHex").GetString(),Convert.ToHexStringLower(authored));
   Assert.Equal(vector.GetProperty("expectedSha256").GetString(),EsDailyCanonical.Hash(EsDailyCanonical.FromJson(raw,true),Limits));
   Assert.Equal(vector.GetProperty("expectedSha256").GetString(),raw.GetProperty("snapshotHash").GetString());
   Assert.Equal(authored,EsDailyCanonical.Encode(EsDailyCanonical.SnapshotValueFromJson(raw),Limits));
   var dto=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(raw,options)!;
   var wireCopy=EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(raw.GetRawText()),Limits);
   Assert.Equal(dto.SnapshotHash,wireCopy.SnapshotHash);
   Assert.Empty(EsDailyContractStructure.ValidateSnapshot(wireCopy,Limits));
   var serialized=JsonSerializer.SerializeToElement(dto,options);
   Assert.Equal(authored,EsDailyCanonical.Encode(EsDailyCanonical.FromJson(serialized,true),Limits));
   var second=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(serialized,options)!;
   Assert.Equal(authored,EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(second,options),true),Limits));
  }
 }
 [Fact] public void TypedExtensionsSurviveDtoPersistenceWithoutBitChanges()
 {
  using var group=Load("morning-bull-profit.opening-group.json"); var options=EsDailySnapshotJson.CreateOptions();
  var original=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(group.RootElement.GetProperty("snapshots")[0],options)!;
  var extended=original with {Extensions=original.Extensions.Add("diagnosticNaN",new EsDailyCanonicalValue.Float64(0x7ff8000000000042UL)).Add("exactNs",new EsDailyCanonicalValue.Integer("1793802780000000000"))};
  var serialized=JsonSerializer.SerializeToElement(extended,options);
  var copy=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(serialized,options)!;
  Assert.Equal(extended.Extensions["diagnosticNaN"],copy.Extensions["diagnosticNaN"]);
  Assert.Equal(extended.Extensions["exactNs"],copy.Extensions["exactNs"]);
  Assert.Equal(EsDailyCanonical.Hash(EsDailyCanonical.FromJson(serialized,true),Limits),EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(copy,options),true),Limits));
 }
 static JsonDocument Load(string file)=>JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures",file)));
}

