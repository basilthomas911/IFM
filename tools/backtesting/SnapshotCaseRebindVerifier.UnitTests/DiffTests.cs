using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotCaseRebindVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotCaseRebindVerifier.UnitTests;
public sealed class DiffTests
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static readonly CompiledOwner Old=new("4d8e6d91cb0a3816be47bdb8d9d2f3214073bd8f6215caccdbb227dce154713f",Guid.Parse("ecf9d369-baf7-4cab-9560-b377a2680687"));
 static readonly CompiledOwner New=new("94c7eeff495591c6779e51e874a9c4324280d314efc4a5326c3527d03ce1fefc",Guid.Parse("ea907b56-bf01-4c66-a78a-57348bc3e7de"));
 static byte[] Before()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"old-case.json"));
 static byte[] After()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"new-case.json"));
 static byte[] Mutate(string path,string value,bool rehash=true)
 {
  var node=JsonNode.Parse(After())!;var keys=path.Split('/');JsonNode parent=node;foreach(var key in keys[..^1])parent=parent is JsonArray?parent[int.Parse(key)]!:parent[key]!;
  parent[keys[^1]]=value;
  if(!rehash)return JsonSerializer.SerializeToUtf8Bytes(node,Json);
  var c=node.Deserialize<EsDailySnapshotCase>(Json)!;
  c=c with{Snapshots=c.Snapshots.Select(s=>s with{SnapshotHash=EsDailySnapshotWire.Hash(s,RebindVerifier.Limits)}).ToImmutableArray()};
  c=c with{ContentHash=RebindVerifier.CaseHash(c)};return JsonSerializer.SerializeToUtf8Bytes(c,Json);
 }
 [Fact]public void GenuineCompiledOwnerOnlyRebindPassesIndependentPureCodecVerification()
 {var proof=RebindVerifier.Verify(Before(),After(),Old,New);Assert.Equal(4,proof.Snapshots);Assert.Equal(25,proof.AllowedChangedPaths.Length);Assert.Single(proof.Groups);Assert.NotEqual(proof.Groups[0].Before,proof.Groups[0].After);Assert.Equal("96a2f03ab7580b6890c2afec69b9fc770761fdeb7512cfed36ced2c5343319d7",proof.OldCaseSha256);}
 [Theory]
 [InlineData("snapshots/0/market/value/bid/value/exactText","6002.00")]
 [InlineData("snapshots/0/financialObservation/value/cash/value/exactText","50001")]
 [InlineData("snapshots/0/observationCut/value/signalCreatedNs/value/exactText","1793802780000000100")]
 [InlineData("snapshots/0/identity/builderVersion","ChangedProducer.v2")]
 [InlineData("snapshots/0/configuration/value/effectiveEndNs/value/exactText","1793806380000000100")]
 [InlineData("snapshots/0/trigger/value/price/value/bitsHex","40b7730000000000")]
 public void RehashedEconomicSourceAuthorityTimeOrVersionMutationStillRejected(string path,string value)
 {var changed=Mutate(path,value);var error=Assert.Throws<InvalidDataException>(()=>RebindVerifier.Verify(Before(),changed,Old,New));Assert.Contains("Unlisted case change",error.Message);}
 [Fact]public void ForgedProtectionSelfHashIsNotAcceptedAsAnAllowedPath()
 {var changed=Mutate("snapshots/0/extensions/ES.Daily.ResolvedProtectionConstruction.v1/value/contentHash/value",new('f',64));Assert.Throws<InvalidDataException>(()=>RebindVerifier.Verify(Before(),changed,Old,New));}
 [Fact]public void StaleOrForgedSnapshotHashFailsDespiteOnlyAllowedFieldNames()
 {var changed=Mutate("snapshots/0/snapshotHash",new('f',64),false);Assert.ThrowsAny<Exception>(()=>RebindVerifier.Verify(Before(),changed,Old,New));}
 [Fact]public void ForgedCaseHashFailsDespiteOnlyAllowedFieldName()
 {var changed=Mutate("contentHash",new('f',64),false);Assert.Throws<InvalidDataException>(()=>RebindVerifier.Verify(Before(),changed,Old,New));}
 [Fact]public void AClaimedDifferentActualModuleCannotAuthorizeTheSameNewBytes()
 {Assert.Throws<InvalidDataException>(()=>RebindVerifier.Verify(Before(),After(),Old,New with{Mvid=Guid.NewGuid()}));}
 [Theory][InlineData("decision")][InlineData("price")][InlineData("scope")]
 public void ExpectedTuplePriceOrScopeCannotChangeWhileCaseShaIsRebound(string field)
 {
  var old=System.Text.Encoding.UTF8.GetBytes("{\"caseSha256\":\"old\",\"decision\":\"Selected\",\"price\":\"6002.25\",\"scope\":\"original\"}");
  var node=JsonNode.Parse(old)!;node["caseSha256"]="new";node[field]="altered";
  Assert.Throws<InvalidDataException>(()=>RebindVerifier.VerifyExpected(old,JsonSerializer.SerializeToUtf8Bytes(node),"old","new"));
 }
 [Fact]public void ExactExpectedOutcomeContentMayChangeOnlyItsRawCasePin()
 {var old=System.Text.Encoding.UTF8.GetBytes("{\"caseSha256\":\"old\",\"outcome\":\"Selected\"}");var current=System.Text.Encoding.UTF8.GetBytes("{\"caseSha256\":\"new\",\"outcome\":\"Selected\"}");RebindVerifier.VerifyExpected(old,current,"old","new");}
 [Fact]public void DuplicateJsonPropertiesAndDifferentNumericLexemesCannotDisappearInDiff()
 {
  using var a=JsonDocument.Parse("{\"value\":1}");using var b=JsonDocument.Parse("{\"value\":1.0}");Assert.Equal(["/value"],RebindVerifier.Differences(a.RootElement,b.RootElement));
  using var duplicate=JsonDocument.Parse("{\"value\":1,\"value\":1}");Assert.Throws<ArgumentException>(()=>RebindVerifier.Differences(a.RootElement,duplicate.RootElement));
 }
}
