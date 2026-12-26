using System.Text.Json;
namespace Ifm.SnapshotCaseRebindVerifier;
public static partial class RebindVerifier
{
 public static object VerifyExpectedIndexes(string repo,string root,IReadOnlyList<RebindCaseProof> proofs)
 {
  var cases=proofs.ToDictionary(p=>p.NewCaseSha256,StringComparer.Ordinal);var total=0;var indexes=new List<object>();var aliases=new HashSet<string>();
  foreach(var family in new[]{"matrix12","afbear3"})
  {
   var path=Path.Combine(root,family,"expected-index.json");var data=ReadFile(path,4*1024*1024);using var doc=JsonDocument.Parse(data);
   if(doc.RootElement.GetProperty("schema").GetString()!="IFM.SP10.MatrixExpectedIndex.v1")throw new InvalidDataException("Expected index schema changed.");
   var rows=doc.RootElement.GetProperty("expected");if(rows.GetArrayLength()!=(family=="matrix12"?12:3))throw new InvalidDataException("Exact expected index count required.");
   foreach(var row in rows.EnumerateArray())
   {
    var alias=row.GetProperty("caseAlias").GetString()!;var source=row.GetProperty("caseSha256").GetString()!;var expectedPath=Path.GetFullPath(row.GetProperty("expectedPath").GetString()!);
    if(!aliases.Add(alias)||!cases.ContainsKey(source)||!expectedPath.StartsWith(Path.Combine(root,family)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||Path.GetFileName(expectedPath)!="expected.json")throw new InvalidDataException("Expected index alias/source/path conflict.");
    var raw=ReadFile(expectedPath,4*1024*1024);if(Hash(raw)!=row.GetProperty("expectedSha256").GetString())throw new InvalidDataException("Expected index file digest conflict.");
    using var expectation=JsonDocument.Parse(raw);if(expectation.RootElement.GetProperty("caseSha256").GetString()!=source||Hash(ReadFile(Path.Combine(Path.GetDirectoryName(expectedPath)!,"case.json"),32*1024*1024))!=source)throw new InvalidDataException("Expected index does not bind actual case bytes.");total++;
   }
   indexes.Add(new{Family=family,Sha256=Hash(data),Entries=rows.GetArrayLength()});
  }
  var old=ReadFile(Path.Combine(repo,".artifacts/sp10/afbear-window-supplement-v1/20261219T210428476438Z/boundary-expected-fields.json"),4*1024*1024);
  var current=ReadFile(Path.Combine(root,"afbear3/boundary-expected-fields.json"),4*1024*1024);if(!old.AsSpan().SequenceEqual(current))throw new InvalidDataException("Preauthored AF Bear boundary oracle changed.");
  return new{ExpectedFiles=total,BoundaryOracleSha256=Hash(current),Indexes=indexes};
 }
}
