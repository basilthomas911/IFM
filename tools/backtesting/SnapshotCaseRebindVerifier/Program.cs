using System.Text.Json;
using Ifm.SnapshotCaseRebindVerifier;
if(args.Length!=3)throw new ArgumentException("<repository root> <new rebound16 root> <new report file>");
var repo=Path.GetFullPath(args[0]);var root=Path.GetFullPath(args[1]);if(File.Exists(args[2]))throw new IOException("New report required.");
var oldOwner=CompiledOwner.Read(Path.Combine(repo,".artifacts/sp11a/worker-component-v2-20261219T1916432766104Z/TomasAI.IFM.Domain.Trade.dll"));
var newOwner=CompiledOwner.Read(Path.Combine(repo,".artifacts/sp11b/candidate-core-build-v4/closure/TomasAI.IFM.Domain.Trade.dll"));
if(oldOwner!=new CompiledOwner("4d8e6d91cb0a3816be47bdb8d9d2f3214073bd8f6215caccdbb227dce154713f",Guid.Parse("ecf9d369-baf7-4cab-9560-b377a2680687"))||newOwner!=new CompiledOwner("94c7eeff495591c6779e51e874a9c4324280d314efc4a5326c3527d03ce1fefc",Guid.Parse("ea907b56-bf01-4c66-a78a-57348bc3e7de")))throw new InvalidDataException("Actual compiled owner pins disagree with qualified old/new owners.");
var oldCases=new Dictionary<string,string>(StringComparer.Ordinal){{"MorningBull.FreshRepeat",Path.Combine(repo,".artifacts/sp10/cases/morning-bull-profit-opening-v3-20261219T201651579930Z")}};
var originalSeals=new[]{RebindVerifier.VerifyOriginalSeal(Path.Combine(repo,".artifacts/sp10/matrix-cases-v1/20261219T203818428836Z"),"204d67af1563becd9abe3fcb3c48c36e4223d992ec38fef61f2811a050c87644"),RebindVerifier.VerifyOriginalSeal(Path.Combine(repo,".artifacts/sp10/afbear-window-supplement-v1/20261219T210428476438Z"),"a9053c111e8954c8b39510d5afd455be57620e3889d971dbe6b7b92f02d6e51d")};
foreach(var index in new[]{".artifacts/sp10/matrix-cases-v1/20261219T203818428836Z/expected-index.json",".artifacts/sp10/afbear-window-supplement-v1/20261219T210428476438Z/expected-index.json"})
{using var doc=JsonDocument.Parse(Read(Path.Combine(repo,index),4*1024*1024));foreach(var value in doc.RootElement.GetProperty("expected").EnumerateArray())oldCases.Add(value.GetProperty("caseAlias").GetString()!,Path.GetDirectoryName(value.GetProperty("expectedPath").GetString())!);}
using var inputs=JsonDocument.Parse(Read(Path.Combine(root,"all-input-index.json"),4*1024*1024));var rows=inputs.RootElement.GetProperty("cases").EnumerateArray().ToArray();if(rows.Length!=16||oldCases.Count!=16)throw new InvalidDataException("Exact16case roster required.");
var seen=new HashSet<string>();var proofs=new List<RebindCaseProof>();var files=new List<object>();
foreach(var row in rows)
{
 var alias=row.GetProperty("caseAlias").GetString()!;if(!seen.Add(alias)||!oldCases.TryGetValue(alias,out var oldDirectory))throw new InvalidDataException("Foreign/duplicate case alias.");
 var directory=Path.GetFullPath(row.GetProperty("directory").GetString()!);if(!directory.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("New case escaped rebound root.");
 var before=Read(Path.Combine(oldDirectory,"case.json"),32*1024*1024);var after=Read(Path.Combine(directory,"case.json"),32*1024*1024);var proof=RebindVerifier.Verify(before,after,oldOwner,newOwner);
 if(alias=="MorningBull.FreshRepeat"&&proof.OldCaseSha256!="96a2f03ab7580b6890c2afec69b9fc770761fdeb7512cfed36ced2c5343319d7")throw new InvalidDataException("Original opening case raw pin conflict.");
 if(row.GetProperty("caseSha256").GetString()!=proof.NewCaseSha256||row.GetProperty("caseContentHash").GetString()!=proof.NewCaseCanonicalHash||row.GetProperty("uniqueGroups").GetInt32()!=proof.Groups.Length)throw new InvalidDataException("Input index derived hash/group conflict.");
 files.Add(new{Case=alias,Files=RebindVerifier.Auxiliary(oldDirectory,directory,proof,alias=="MorningBull.FreshRepeat")});
 if(alias!="MorningBull.FreshRepeat"&&!File.Exists(Path.Combine(directory,"expected.json")))throw new InvalidDataException("Preauthored expected file absent.");proofs.Add(proof);
}
var expectedIndexes=RebindVerifier.VerifyExpectedIndexes(repo,root,proofs);
var output=new{Schema="IFM.SP10.IndependentReboundCaseVerification.v1",OldOwner=oldOwner,NewOwner=newOwner,OriginalSeals=originalSeals,Cases=proofs.Count,Snapshots=proofs.Sum(p=>p.Snapshots),Groups=proofs.Sum(p=>p.Groups.Length),AllowedLeafChanges=proofs.Sum(p=>p.AllowedChangedPaths.Length),EconomicsUnchanged=true,PreauthoredMatrixOutcomesUnchanged=true,RuntimeOrEvaluatorInvoked=false,Proofs=proofs,AuxiliaryFiles=files,ExpectedIndexes=expectedIndexes};
var bytes=JsonSerializer.SerializeToUtf8Bytes(output,new JsonSerializerOptions{WriteIndented=true});using(var destination=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write,FileShare.Read))destination.Write(bytes);Console.WriteLine(JsonSerializer.Serialize(new{Cases=proofs.Count,Snapshots=proofs.Sum(p=>p.Snapshots),LeafChanges=proofs.Sum(p=>p.AllowedChangedPaths.Length),Sha256=RebindVerifier.Hash(bytes)}));
static byte[] Read(string path,int maximum){var file=new FileInfo(path);if(file.Length is <1||file.Length>maximum)throw new InvalidDataException("Input byte bound.");return File.ReadAllBytes(path);}
