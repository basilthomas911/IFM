using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
namespace TomasAI.IFM.Application.Backtesting.CaseCoverage;
internal static class SourceComponentOwnerQualification
{
 internal const string Profile="90df6c3ec7b0bf49dbdf010578fe26f801775eda012426d27fd52575acc0863c";
 internal const string Historical="bcb29e979e0ee53e32d31399152c714778586a0c773bdc98d97ea2c4e38e54ec";
 internal static void RequireOriginalCodec(string format,string codec)
 {
  var expected=format=="Pricing"?"Json.NormalPricingReferenceProof.v1":"Bytes.ComponentQualificationOriginal.v1";
  if(format is not ("Pricing" or "Trx" or "Json" or "Provenance")||codec!=expected)throw new InvalidDataException("COVERAGE.COMPONENT_ORIGINAL_CODEC");
 }
 internal static void RequireSuccessfulTrx(byte[] bytes)
 {
  using var stream=new MemoryStream(bytes,false);var xml=System.Xml.Linq.XDocument.Load(stream);var counters=xml.Descendants().Single(e=>e.Name.LocalName=="Counters");long N(string name)=>long.Parse(counters.Attribute(name)?.Value??"0",System.Globalization.CultureInfo.InvariantCulture);if(N("total")<1||N("passed")!=N("total")||N("failed")!=0||N("notExecuted")!=0)throw new InvalidDataException("COVERAGE.COMPONENT_ORIGINAL_TRX");
 }
 internal static string BinarySet(JsonObject reference)=>CanonicalJson.Hash(new JsonArray(reference["artifacts"]!.AsArray().Where(n=>n!["schemaId"]!.GetValue<string>() is "Binary.Dll.v1" or "Binary.Exe.v1").OrderBy(n=>n!["role"]!.GetValue<string>(),StringComparer.Ordinal).Select(n=>(JsonNode)new JsonObject{["role"]=n!["role"]!.DeepClone(),["schemaId"]=n["schemaId"]!.DeepClone(),["bytes"]=n["bytes"]!.DeepClone(),["sha256"]=n["sha256"]!.DeepClone()}).ToArray()));
 internal static void Header(JsonObject proof,string trustedSha,string actualSha,string inventorySha,string binarySet)
 {
  if(trustedSha.Length!=64||trustedSha!=actualSha)throw new InvalidDataException("COVERAGE.COMPONENT_OWNER_PROOF_NOT_TRUSTED");
  if(proof["Version"]?.GetValue<int>()!=1||proof["Scope"]?.GetValue<string>()!="SourceAndComponentQualified"||proof["Workload"]?.GetValue<string>()!="DailyFutures.v1"||proof["OptionsExcluded"]?.GetValue<bool>()!=true||proof["NormalApplicationStarted"]?.GetValue<bool>()!=false||proof["FullLifecycleExecuted"]?.GetValue<bool>()!=false||proof["SourceIdentityInventorySha256"]?.GetValue<string>()!=inventorySha||proof["ReferenceBinarySetSha256"]?.GetValue<string>()!=binarySet||proof["InheritedProfileSha256"]?.GetValue<string>()!=Profile||proof["HistoricalW01RuntimeProofSha256"]?.GetValue<string>()!=Historical)throw new InvalidDataException("COVERAGE.COMPONENT_OWNER_SCOPE_OR_IDENTITY");
 }
 internal static JsonObject Validate(AcceptedCasePackage package,JsonObject reference,JsonObject registry,string? trustedProof)
 {
  var artifact=package.Artifacts.Single(a=>a.SchemaId=="Json.SourceComponentOwnerQualification.v1");var proof=JsonNode.Parse(artifact.ReadBytes())!.AsObject();
  Header(proof,trustedProof??"",artifact.Sha256,reference["sourceIdentity"]!["modifications"]!["sha256"]!.GetValue<string>(),BinarySet(reference));
  var inherited=package.Artifacts.Single(a=>a.SchemaId=="Json.NormalCapabilityProfile.v1");if(inherited.Sha256!=Profile||!package.Artifacts.Any(a=>a.SchemaId=="Json.W01RuntimeAdmission.v1"&&a.Sha256==Historical))throw new InvalidDataException("COVERAGE.HISTORICAL_CONTRACTS_MISSING");
  var profile=JsonNode.Parse(inherited.ReadBytes())!["Components"]!.AsArray().ToDictionary(n=>n!["Id"]!.GetValue<string>(),n=>n!);
  var owners=proof["Components"]!.AsArray().ToDictionary(n=>n!["Id"]!.GetValue<string>(),n=>n!);
  if(owners.Count!=registry["components"]!.AsArray().Count)throw new InvalidDataException("COVERAGE.COMPONENT_OWNER_ROSTER");
  foreach(var component in registry["components"]!.AsArray())
  {
   var id=component!["id"]!.GetValue<string>();if(!owners.TryGetValue(id,out var owner)||!profile.TryGetValue(id,out var contract))throw new InvalidDataException("COVERAGE.COMPONENT_OWNER_MISSING:"+id);
   var hash=component["binarySha256"]!.GetValue<string>();if(owner["BinarySha256"]?.GetValue<string>()!=hash)throw new InvalidDataException("COVERAGE.COMPONENT_BINARY:"+id);
   var binary=package.Artifacts.Single(a=>a.SchemaId=="Binary.Dll.v1"&&a.Sha256==hash);using var stream=new MemoryStream(binary.ReadBytes(),false);using var pe=new PEReader(stream);var metadata=pe.GetMetadataReader();var type=owner["Type"]!.GetValue<string>();
   string Name(TypeDefinitionHandle h){var value=metadata.GetTypeDefinition(h);var parent=value.GetDeclaringType();return parent.IsNil?(metadata.GetString(value.Namespace) is{Length:>0} ns?ns+".":"")+metadata.GetString(value.Name):Name(parent)+"+"+metadata.GetString(value.Name);}
   if(!metadata.TypeDefinitions.Any(h=>Name(h)==type))throw new InvalidDataException("COVERAGE.COMPONENT_ACTUAL_TYPE:"+id);
   foreach(var (requested,provided) in new[]{("apiContracts","RequiredApiSignatures"),("timerOwners","LogicalTimerOwners"),("sourceRoles","SourceIds")}){var allowed=contract[provided]!.AsArray().Select(n=>n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);if(component[requested]!.AsArray().Any(n=>!allowed.Contains(n!.GetValue<string>())))throw new InvalidDataException("COVERAGE.COMPONENT_UNSUPPORTED_CONTRACT:"+id);}
  }
  var evidence=proof["Evidence"]!.AsArray();foreach(var kind in new[]{"ResourceProvisionRetire","FinancialTransactionGuards","NewHistoryQualification","HistoryReuse","MaterializedInputPolicy","NativeContracts","FinancialRecipeAndPolicy","ActualNatsSocket","RecordedClosingQuoteBounds","SourceFileGuards"})
  {
   var row=evidence.Single(n=>n!["Kind"]!.GetValue<string>()==kind)!;var input=package.Resolve(row["Artifact"]!.AsObject());if(input.SchemaId!="Json.ComponentQualificationEvidence.v1")throw new InvalidDataException("COVERAGE.COMPONENT_EVIDENCE_CODEC");var observation=JsonNode.Parse(input.ReadBytes())!;if(observation["Status"]?.GetValue<string>()!="Passed")throw new InvalidDataException("COVERAGE.COMPONENT_EVIDENCE_NOT_PASSED:"+kind);
   var originals=observation["Originals"]!.AsArray();var substantive=0;
   foreach(var original in originals)
   {
    var raw=package.Resolve(original!["Artifact"]!.AsObject());var recorded=original["Pin"]!;var format=original["Format"]!.GetValue<string>();RequireOriginalCodec(format,raw.SchemaId);if(raw.Sha256!=recorded["Sha256"]!.GetValue<string>()||raw.Bytes!=recorded["Bytes"]!.GetValue<long>())throw new InvalidDataException("COVERAGE.COMPONENT_ORIGINAL_PIN");
    if(format=="Trx")
    {RequireSuccessfulTrx(raw.ReadBytes());substantive++;}
    else if(format=="Json"){if(JsonNode.Parse(raw.ReadBytes())!["Status"]?.GetValue<string>()!="Passed")throw new InvalidDataException("COVERAGE.COMPONENT_ORIGINAL_JSON");substantive++;}
    else if(format=="Pricing")
    {var pricing=JsonNode.Parse(raw.ReadBytes())!;if(decimal.Parse(pricing["MidpointToNaturalFraction"]!.ToString(),System.Globalization.CultureInfo.InvariantCulture)!=0.50m||pricing["MaximumAdverseMoveTicks"]!.GetValue<int>()!=0||pricing["ParameterImportOverridesComposition"]!.GetValue<bool>()||pricing["ApplicationStarted"]!.GetValue<bool>())throw new InvalidDataException("COVERAGE.COMPONENT_ORIGINAL_PRICING");substantive++;}
    else if(format=="Provenance"){_=JsonNode.Parse(raw.ReadBytes());}
    else throw new InvalidDataException("COVERAGE.COMPONENT_ORIGINAL_FORMAT");
   }
   if(substantive<1)throw new InvalidDataException("COVERAGE.COMPONENT_NO_SUBSTANTIVE_ORIGINAL");
  }
  return new(){["profileSha256"]=Profile,["historicalRuntimeProofSha256"]=Historical,["componentOwnerProofSha256"]=artifact.Sha256,["components"]=owners.Count,["newStartupClaim"]=false,["qualificationScope"]="SourceAndComponentQualified"};
 }
}
