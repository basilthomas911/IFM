using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class CanonicalTests
{
 static readonly EsDailyCanonicalLimits Limits=new(64,1048576,10000);
 [Fact] public void IndependentVectorsRoundTrip()
 {
  using var d=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/canonical-vectors.json")));
  foreach(var v in d.RootElement.GetProperty("vectors").EnumerateArray()) {
   var n=JsonSerializer.Deserialize<EsDailyCanonicalValue>(v.GetProperty("node"))!;
   Assert.Equal(v.GetProperty("expectedHex").GetString(),Convert.ToHexStringLower(EsDailyCanonical.Encode(n,Limits)));
   Assert.Equal(v.GetProperty("expectedSha256").GetString(),EsDailyCanonical.Hash(n,Limits));
   var copy=JsonSerializer.Deserialize<EsDailyCanonicalValue>(JsonSerializer.Serialize(n))!;
   Assert.Equal(EsDailyCanonical.Encode(n,Limits),EsDailyCanonical.Encode(copy,Limits));
  }
 }
 [Fact] public void IndependentIdentities()
 {
  using var d=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/identity-vectors.json")));
  foreach(var v in d.RootElement.GetProperty("vectors").EnumerateArray()) {
   string S(string k)=>v.GetProperty(k).GetString()!;
   var trigger=Guid.Parse(S("originalTriggerId"));
   Assert.Equal(S("evaluationId"),EsDailyCanonicalIdentity.EvaluationId(S("namespace"),S("evaluationScopeId"),trigger,S("strategyCode"),Limits));
   Assert.Equal(S("snapshotId"),EsDailyCanonicalIdentity.SnapshotId(S("namespace"),S("evaluationScopeId"),trigger,S("strategyCode"),Limits));
   Assert.Equal(S("groupId"),EsDailyCanonicalIdentity.GroupId(S("namespace"),S("evaluationScopeId"),trigger,Limits));
  }
 }
 [Fact] public void TechnicalFailuresNeverBecomeBusinessDefaults()
 {
  Assert.Throws<NotSupportedException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.Null(),Limits,"v2"));
  Assert.Throws<InvalidDataException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.String("abc"),new(2,2,1)));
  Assert.Throws<EncoderFallbackException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.String("\ud800"),Limits));
  Assert.Throws<InvalidDataException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.List([new EsDailyCanonicalValue.Null()]),new(1,100,10)));
  Assert.Throws<InvalidDataException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>("x",new EsDailyCanonicalValue.Null()),KeyValuePair.Create<string,EsDailyCanonicalValue>("x",new EsDailyCanonicalValue.Null())]),Limits));
  Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<EsDailyCanonicalValue>("{\"type\":\"Map\",\"value\":{\"x\":{\"type\":\"Null\"},\"x\":{\"type\":\"Null\"}}}"));
  Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<EsDailyCanonicalValue>("{\"type\":\"Unknown\"}"));
 }
 [Fact] public void BoundsApplyToTextKeysAndTransport()
 {
  Assert.Throws<ArgumentNullException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.Null(),null!));
  Assert.Throws<InvalidDataException>(()=>EsDailyCanonical.Encode(new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>(new string('x',1000),new EsDailyCanonicalValue.Null())]),new(3,100,10)));
  Assert.Throws<InvalidDataException>(()=>EsDailyCanonical.ParseTaggedJson(new byte[101],new(3,100,10)));
 }
 [Fact] public void OuterHashExcludedButNestedEvidenceRetained()
 {
  using var a=JsonDocument.Parse("{\"snapshotHash\":\"a\",\"nested\":{\"snapshotHash\":\"original\"},\"n\":{\"numericType\":\"Float64\",\"bitsHex\":\"8000000000000000\"}}");
  using var b=JsonDocument.Parse("{\"snapshotHash\":\"b\",\"nested\":{\"snapshotHash\":\"original\"},\"n\":{\"numericType\":\"Float64\",\"bitsHex\":\"8000000000000000\"}}");
  Assert.Equal(EsDailyCanonical.Hash(EsDailyCanonical.FromJson(a.RootElement,true),Limits),EsDailyCanonical.Hash(EsDailyCanonical.FromJson(b.RootElement,true),Limits));
  Assert.NotEqual(EsDailyCanonical.Hash(EsDailyCanonical.FromJson(a.RootElement),Limits),EsDailyCanonical.Hash(EsDailyCanonical.FromJson(b.RootElement),Limits));
 }
 [Theory][InlineData("1e5")][InlineData("+1")][InlineData("01")][InlineData(" 1")]
 public void DecimalHasNoImplicitNumericConversions(string s)=>Assert.Throws<InvalidDataException>(()=>EsDailyCanonical.NormalizeDecimal(s));
}

