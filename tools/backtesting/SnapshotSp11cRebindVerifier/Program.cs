using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotCaseRebindVerifier;
if(args.Length!=3)throw new ArgumentException("<repo> <new SP11c rebound root> <NEW independent review>");
var repo=Path.GetFullPath(args[0]);var root=Path.GetFullPath(args[1]);if(File.Exists(args[2]))throw new IOException("New review required.");
var oldRoot=Path.Combine(repo,".artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z");
var oldOwner=CompiledOwner.Read(Path.Combine(repo,".artifacts/sp11b/candidate-core-build-v4/closure/TomasAI.IFM.Domain.Trade.dll"));
var newOwner=CompiledOwner.Read(Path.Combine(repo,".artifacts/sp11c/shared-clock-paper-reference-v1/frozen-v1/clock-closure/TomasAI.IFM.Domain.Trade.dll"));
if(oldOwner.Sha256!="94c7eeff495591c6779e51e874a9c4324280d314efc4a5326c3527d03ce1fefc"||oldOwner.Mvid!=Guid.Parse("ea907b56-bf01-4c66-a78a-57348bc3e7de")||newOwner.Sha256!="aa8c476ddcd8249ede1687a7fcdd178b0d866f809c2dba9033d2adf730480f03"||newOwner.Mvid!=Guid.Parse("664230d0-a623-4fa6-bc0b-2bfd50044e18"))throw new InvalidDataException("Exact qualified compiled owners required.");
if(RebindVerifier.Hash(Read(Path.Combine(oldRoot,"source-receipt.json")))!="2b987540738950f4b8c8931c18329a8c3f3c6b64ebd65c4dd20f64574236c881")throw new InvalidDataException("Old main seal changed.");
var originalSeals=new[]{RebindVerifier.VerifyOriginalSeal(Path.Combine(oldRoot,"matrix12"),"a203a30b02741bea7a4def7840f05404c100369cbd308a5669c8d1f422207e76"),RebindVerifier.VerifyOriginalSeal(Path.Combine(oldRoot,"afbear3"),"a3fbbf09ba2e3becc8b273e90ffc8d7b3483fb3599bbcc862c2f2213f7ca428c")};
using var originalIndex=JsonDocument.Parse(Read(Path.Combine(oldRoot,"all-input-index.json")));using var newIndex=JsonDocument.Parse(Read(Path.Combine(root,"all-input-index.json")));
var originals=originalIndex.RootElement.GetProperty("cases").EnumerateArray().ToDictionary(r=>r.GetProperty("caseAlias").GetString()!,r=>r.GetProperty("directory").GetString()!,StringComparer.Ordinal);
var rows=newIndex.RootElement.GetProperty("cases").EnumerateArray().ToArray();if(rows.Length!=16||originals.Count!=16)throw new InvalidDataException("Exact16case roster required.");
var proofs=new List<RebindCaseProof>();var pins=new List<object>();var seen=new HashSet<string>();var expected=0;var corruptions=0;
foreach(var row in rows){
 var alias=row.GetProperty("caseAlias").GetString()!;if(!seen.Add(alias)||!originals.TryGetValue(alias,out var beforeRoot))throw new InvalidDataException("Foreign/duplicate case alias.");
 var afterRoot=Path.GetFullPath(row.GetProperty("directory").GetString()!);Within(root,afterRoot);var oldBytes=Read(Path.Combine(beforeRoot,"case.json"));var newBytes=Read(Path.Combine(afterRoot,"case.json"));
 var proof=RebindVerifier.Verify(oldBytes,newBytes,oldOwner,newOwner);
 if(row.GetProperty("caseSha256").GetString()!=proof.NewCaseSha256||row.GetProperty("caseContentHash").GetString()!=proof.NewCaseCanonicalHash||row.GetProperty("uniqueGroups").GetInt32()!=proof.Groups.Length)throw new InvalidDataException("Input-index logical/raw/group mismatch.");
 var oldFiles=Directory.GetFiles(beforeRoot,"*",SearchOption.AllDirectories).Select(p=>Path.GetRelativePath(beforeRoot,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);var newFiles=Directory.GetFiles(afterRoot,"*",SearchOption.AllDirectories).Select(p=>Path.GetRelativePath(afterRoot,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
 if(!oldFiles.SetEquals(newFiles))throw new InvalidDataException("Additional/absent authored assets.");
 foreach(var relative in oldFiles){if(relative=="case.json")continue;var source=Path.Combine(beforeRoot,relative);var before=Read(source);var after=Read(Path.Combine(afterRoot,relative));
  if(relative=="expected.json"){
   source=alias=="AfternoonBullFade.OutsideWindow"?Path.Combine(repo,".artifacts/sp10/regime-boundary-oracle-supplement-v1/20261220T004359461814Z/AfternoonBullFade.OutsideWindow.expected.json"):Path.Combine(repo,".artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z",Path.GetRelativePath(oldRoot,beforeRoot),"expected.json");
   before=Read(source);RebindVerifier.VerifyExpected(before,after,proof.OldCaseSha256,proof.NewCaseSha256);expected++;
   var bad=JsonNode.Parse(after)!.AsObject();bad["caseSha256"]=proof.OldCaseSha256;Reject(()=>RebindVerifier.VerifyExpected(before,JsonSerializer.SerializeToUtf8Bytes(bad),proof.OldCaseSha256,proof.NewCaseSha256));corruptions++;
  }else if(!before.AsSpan().SequenceEqual(after))throw new InvalidDataException("Changed source/config/clock/effect/oracle asset: "+relative);
  pins.Add(new{CaseAlias=alias,Asset=relative,OriginalSource=source,BeforeSha256=RebindVerifier.Hash(before),AfterSha256=RebindVerifier.Hash(after)});
 }
 // Independently reject a numeric/economic change and a stale derived hash on EVERY case.
 var tampered=JsonNode.Parse(newBytes)!.AsObject();tampered["snapshots"]![0]!["snapshotHash"]="tampered";Reject(()=>RebindVerifier.Verify(oldBytes,JsonSerializer.SerializeToUtf8Bytes(tampered),oldOwner,newOwner));corruptions++;
 var changed=JsonNode.Parse(newBytes)!.AsObject();changed["caseId"]="foreign-independent-corruption";Reject(()=>RebindVerifier.Verify(oldBytes,JsonSerializer.SerializeToUtf8Bytes(changed),oldOwner,newOwner));corruptions++;
 var numericChanged=JsonNode.Parse(newBytes)!;if(!ChangeOneNumeric(numericChanged))throw new InvalidDataException("Numeric corruption fixture unavailable.");Reject(()=>RebindVerifier.Verify(oldBytes,JsonSerializer.SerializeToUtf8Bytes(numericChanged),oldOwner,newOwner));corruptions++;
 using(var authored=JsonDocument.Parse(newBytes)){
  foreach(var reference in authored.RootElement.GetProperty("causalSourceManifests").EnumerateArray().Concat(authored.RootElement.GetProperty("operatorConfigurationPreparation").EnumerateArray()).Concat(authored.RootElement.GetProperty("freshState").GetProperty("reusableImmutablePreparation").EnumerateArray())){
   if(!reference.TryGetProperty("locator",out var locator)||locator.ValueKind==JsonValueKind.Null)continue;var resolved=Path.GetFullPath(Path.Combine(afterRoot,locator.GetString()!));Within(afterRoot,resolved);if(RebindVerifier.Hash(Read(resolved))!=reference.GetProperty("contentSha256").GetString())throw new InvalidDataException("Actual relative source/config locator hash mismatch.");
  }
 }
 proofs.Add(proof);
}
if(expected!=15||proofs.Sum(p=>p.Snapshots)!=104||proofs.Sum(p=>p.Groups.Length)!=26||proofs.Sum(p=>p.AllowedChangedPaths.Length)!=640)throw new InvalidDataException("Exact declared counts required.");
var indexes=RebindVerifier.VerifyExpectedIndexes(repo,root,proofs);
var output=new{Schema="IFM.SP11c.IndependentCompiledProvenanceRebinding.v1",Accepted=true,Scope="DataOnly.NotRuntimeAdmission",Cases=16,Snapshots=104,UniqueGroups=26,ExpectedOperatorTuples=520,AllowedLeafChanges=640,CorruptionRejections=corruptions,OldOwner=oldOwner,NewOwner=newOwner,OriginalSeals=originalSeals,SourceInputsUnchanged=true,EconomicValuesUnchanged=true,CalibrationsAndOriginalTimesUnchanged=true,EffectiveReviewedOraclesUnchangedExceptCaseSha=true,OriginalOpeningFinancialOracleUnchanged=true,DatabaseOperations=0,StrategyEvaluations=0,ActualRuntimeOutputsRead=false,Proofs=proofs,AuxiliaryPins=pins,ExpectedIndexes=indexes};
var bytes=JsonSerializer.SerializeToUtf8Bytes(output,new JsonSerializerOptions{WriteIndented=true});using(var f=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write,FileShare.Read))f.Write(bytes);Console.WriteLine(JsonSerializer.Serialize(new{Accepted=true,Cases=16,Snapshots=104,AllowedLeafChanges=640,Corruptions=corruptions,Sha256=RebindVerifier.Hash(bytes)}));
static byte[] Read(string p)=>RebindVerifier.ReadFile(p,32*1024*1024);
static void Within(string root,string child){if(!child.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Path escaped.");}
static void Reject(Action action){try{action();}catch(InvalidDataException){return;}catch(JsonException){return;}throw new InvalidDataException("Independent corruption was accepted.");}
static bool ChangeOneNumeric(JsonNode? node){if(node is JsonObject map){if(map.ContainsKey("exactText")&&map["exactText"] is not null){map["exactText"]="1337.75";return true;}foreach(var pair in map)if(ChangeOneNumeric(pair.Value))return true;}if(node is JsonArray array)foreach(var value in array)if(ChangeOneNumeric(value))return true;return false;}

