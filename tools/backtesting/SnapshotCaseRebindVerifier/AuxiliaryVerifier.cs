using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotCaseRebindVerifier;
public static partial class RebindVerifier
{
 public static IReadOnlyList<object> Auxiliary(string oldRoot,string newRoot,RebindCaseProof proof,bool opening)
 {
  var files=new List<object>();var allowed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var original in Directory.GetFiles(oldRoot,"*",SearchOption.AllDirectories))
  {
   var relative=Path.GetRelativePath(oldRoot,original);allowed.Add(relative);if(relative=="case.json")continue;
   var before=ReadFile(original,32*1024*1024);var after=ReadFile(Path.Combine(newRoot,relative),32*1024*1024);
   if(relative=="expected.json")VerifyExpected(before,after,proof.OldCaseSha256,proof.NewCaseSha256);
   else if(!before.AsSpan().SequenceEqual(after))throw new InvalidDataException("Unlisted auxiliary change: "+relative);
   files.Add(new{Path=relative,OldSha256=Hash(before),NewSha256=Hash(after)});
  }
  if(opening)
  {
   foreach(var extra in new Dictionary<string,string>{{"expected/morning-bull-profit.expected.json","0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef"},{"sources/funding-recipe.json","08eba585c5b453b79291b7381761d4a17fcbcce2eb3eb4db5fda7ffe793c12c7"},{"sources/sp02-opening-facts.json","3915a207eb66d5cc91b0dab6270ccd5e07f8bf007d991e74b0e8aefcd478a5d7"}})
   {
    var path=extra.Key.Replace('/',Path.DirectorySeparatorChar);allowed.Add(path);var bytes=ReadFile(Path.Combine(newRoot,path),4*1024*1024);if(Hash(bytes)!=extra.Value)throw new InvalidDataException("Opening original oracle/source pin conflict.");files.Add(new{Path=path,OriginalPinnedSha256=extra.Value,NewSha256=Hash(bytes)});
   }
  }
  var actual=Directory.GetFiles(newRoot,"*",SearchOption.AllDirectories).Select(p=>Path.GetRelativePath(newRoot,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
  if(!allowed.SetEquals(actual))throw new InvalidDataException("Unexpected/absent rebound auxiliary file.");
  using var doc=JsonDocument.Parse(ReadFile(Path.Combine(newRoot,"case.json"),32*1024*1024));var value=doc.RootElement.Deserialize<EsDailySnapshotCase>(Json)!;
  foreach(var reference in value.CausalSourceManifests.Concat(value.OperatorConfigurationPreparation).Concat(value.FreshState.ReusableImmutablePreparation))
  {
   if(reference.Locator is null)continue;var resolved=Path.GetFullPath(Path.Combine(newRoot,reference.Locator));
   if(!resolved.StartsWith(Path.GetFullPath(newRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||Hash(ReadFile(resolved,4*1024*1024))!=reference.ContentSha256)throw new InvalidDataException("Declared canonical source/config binding changed or escaped.");
  }
  return files;
 }
 public static byte[] ReadFile(string path,int maximum){using var stream=File.OpenRead(path);if(stream.Length is <1||stream.Length>maximum)throw new InvalidDataException("Input byte bound.");var data=new byte[checked((int)stream.Length)];stream.ReadExactly(data);return data;}
}
