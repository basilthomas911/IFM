using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
public sealed class SourceComponentOwnerProofTests
{
 [Theory][InlineData(false)][InlineData(true)]public void Genuine_trx_bytes_accept_BOM_and_plain_UTF8(bool bom)
 {
  var xml=System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun><Counters total=\"3\" passed=\"3\" failed=\"0\" notExecuted=\"0\"/></TestRun>");
  SourceComponentOwnerQualification.RequireSuccessfulTrx(bom?[..System.Text.Encoding.UTF8.GetPreamble(),..xml]:xml);
 }
 [Theory][InlineData(3,2,1,0)][InlineData(3,2,0,1)][InlineData(0,0,0,0)]public void Original_trx_failed_skipped_or_empty_counts_rejected(int total,int passed,int failed,int skipped)
 {
  var xml=System.Text.Encoding.UTF8.GetBytes($"<TestRun><Counters total=\"{total}\" passed=\"{passed}\" failed=\"{failed}\" notExecuted=\"{skipped}\"/></TestRun>");Assert.Throws<InvalidDataException>(()=>SourceComponentOwnerQualification.RequireSuccessfulTrx(xml));
 }
 static string H(char c)=>new(c,64);
 [Fact]public void Pricing_original_keeps_its_existing_package_codec_without_raw_alias()=>SourceComponentOwnerQualification.RequireOriginalCodec("Pricing","Json.NormalPricingReferenceProof.v1");
 [Theory][InlineData("Pricing","Bytes.ComponentQualificationOriginal.v1")][InlineData("Json","Json.NormalPricingReferenceProof.v1")][InlineData("Trx","Json.W01RuntimeAdmission.v1")][InlineData("Unknown","Bytes.ComponentQualificationOriginal.v1")]
 public void Raw_originals_cannot_adopt_foreign_or_unknown_codecs(string format,string codec)=>Assert.Throws<InvalidDataException>(()=>SourceComponentOwnerQualification.RequireOriginalCodec(format,codec));
 static JsonObject Header()=>new(){["Version"]=1,["Scope"]="SourceAndComponentQualified",["Workload"]="DailyFutures.v1",["OptionsExcluded"]=true,["NormalApplicationStarted"]=false,["FullLifecycleExecuted"]=false,["SourceIdentityInventorySha256"]=H('a'),["ReferenceBinarySetSha256"]=H('b'),["InheritedProfileSha256"]=SourceComponentOwnerQualification.Profile,["HistoricalW01RuntimeProofSha256"]=SourceComponentOwnerQualification.Historical};
 [Fact]public void Correct_header_requires_independently_selected_exact_proof_hash()=>SourceComponentOwnerQualification.Header(Header(),H('c'),H('c'),H('a'),H('b'));
 [Theory][InlineData("")][InlineData("foreign")]
 public void Case_embedded_receipt_cannot_add_itself_to_backend_trust(string trust)=>Assert.Throws<InvalidDataException>(()=>SourceComponentOwnerQualification.Header(Header(),trust,H('c'),H('a'),H('b')));
 [Theory][InlineData("Scope")][InlineData("NormalApplicationStarted")][InlineData("FullLifecycleExecuted")][InlineData("ReferenceBinarySetSha256")][InlineData("SourceIdentityInventorySha256")][InlineData("InheritedProfileSha256")]
 public void Wrong_scope_startup_claim_or_foreign_reference_cannot_qualify(string field)
 {
  var value=Header();value[field]=field is "NormalApplicationStarted" or "FullLifecycleExecuted"?JsonValue.Create(true):JsonValue.Create("foreign");
  Assert.Throws<InvalidDataException>(()=>SourceComponentOwnerQualification.Header(value,H('c'),H('c'),H('a'),H('b')));
 }
 [Fact]public void Reference_binary_identity_excludes_qualification_json_to_avoid_self_reference()
 {
  JsonObject Binary()=>new(){["role"]="reference-binary",["schemaId"]="Binary.Dll.v1",["bytes"]=10,["sha256"]=H('a')};
  var reference=new JsonObject{["artifacts"]=new JsonArray(Binary())};var before=SourceComponentOwnerQualification.BinarySet(reference);
  reference["artifacts"]!.AsArray().Add(new JsonObject{["role"]="proof",["schemaId"]="Json.SourceComponentOwnerQualification.v1",["bytes"]=500,["sha256"]=H('b')});
  Assert.Equal(before,SourceComponentOwnerQualification.BinarySet(reference));reference["artifacts"]![0]!["sha256"]=H('c');Assert.NotEqual(before,SourceComponentOwnerQualification.BinarySet(reference));
 }
}
