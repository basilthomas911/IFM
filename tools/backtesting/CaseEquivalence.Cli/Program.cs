using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseEquivalence;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
if(args.Length!=8)throw new ArgumentException("<profile.json> <trusted-profile-sha256> <assertions.json> <left.json> <left-sha256> <right.json> <right-sha256> <new-output-directory>");
var profile=Read(args[0]);var assertions=Read(args[2]);var left=Read(args[3]);var right=Read(args[5]);
var output=Path.GetFullPath(args[7]);if(Directory.Exists(output)||File.Exists(output))throw new IOException("New immutable output directory required");
Directory.CreateDirectory(output);
var json=new JsonSerializerOptions{WriteIndented=true};
await Write("profile.raw.json",profile);await Write("assertions.raw.json",assertions);await Write("left.raw.json",left);await Write("right.raw.json",right);
EquivalenceResult result;
try
{
 if(BusinessEquivalence.Hash(left)!=args[4]||BusinessEquivalence.Hash(right)!=args[6])throw new InvalidDataException("EQUIVALENCE.INPUT_PIN");
 result=new BusinessEquivalence(profile,args[1],assertions).Compare(left,right);
}
catch(Exception error)when(error is InvalidDataException or JsonException or CaseContractException or FormatException or OverflowException)
{
 await Write("comparison-rejected.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Status="Rejected",Scope="BusinessEquivalence.v1_ComponentComparisonOnly",ErrorType=error.GetType().Name,Reason="Pinned profile or bounded evidence contract rejected",RawEvidenceRetained=true,NormalizedEvidenceAvailable=false,TradingAuthorized=false,LifecycleQualified=false},json));
 Console.WriteLine(JsonSerializer.Serialize(new{Status="Rejected",RawEvidenceRetained=true,Output=output}));return 3;
}

await Write("left.normalized.json",JsonSerializer.SerializeToUtf8Bytes(result.LeftNormalized,json));await Write("right.normalized.json",JsonSerializer.SerializeToUtf8Bytes(result.RightNormalized,json));
await Write("id-map.json",JsonSerializer.SerializeToUtf8Bytes(result.IdMap,json));await Write("excluded-fields.json",JsonSerializer.SerializeToUtf8Bytes(result.ExcludedFields,json));await Write("field-differences.json",JsonSerializer.SerializeToUtf8Bytes(result.Differences,json));
var artifacts=Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p=>new{Name=Path.GetFileName(p),Bytes=new FileInfo(p).Length,Sha256=BusinessEquivalence.Hash(File.ReadAllBytes(p))}).ToArray();
var assembly=typeof(BusinessEquivalence).Assembly.Location;
await Write("comparison-receipt.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Status=result.Equivalent?"Equivalent":"Different",result.Scope,result.ProfileSha256,result.AssertionsSha256,result.LeftRawSha256,result.RightRawSha256,Artifacts=artifacts,ComparatorAssembly=new{Path=assembly,Sha256=BusinessEquivalence.Hash(File.ReadAllBytes(assembly))},ContractsAssembly=new{Path=typeof(CaseContractValidator).Assembly.Location,Sha256=BusinessEquivalence.Hash(File.ReadAllBytes(typeof(CaseContractValidator).Assembly.Location))},GeneratedMappings=result.IdMap.Length,FieldDifferences=result.Differences.Length,NormalApplicationStarted=false,FinancialLifecycleExecuted=false,LifecycleQualified=false},json));
Console.WriteLine(JsonSerializer.Serialize(new{Status=result.Equivalent?"Equivalent":"Different",Differences=result.Differences.Length,Output=output,LifecycleQualified=false}));return result.Equivalent?0:2;
static byte[] Read(string path){if(new FileInfo(path).Length is <2 or >4194304)throw new InvalidDataException("Bounded input required");return File.ReadAllBytes(path);}
async Task Write(string name,byte[] bytes){await using var file=new FileStream(Path.Combine(output,name),FileMode.CreateNew,FileAccess.Write,FileShare.None);await file.WriteAsync(bytes);await file.FlushAsync();file.Flush(true);}
