using System.Text.Json;
namespace Ifm.SnapshotCaseRebindVerifier;
public static partial class RebindVerifier
{
 static string Escape(string text)=>text.Replace("~","~0",StringComparison.Ordinal).Replace("/","~1",StringComparison.Ordinal);
 public static List<string> Differences(JsonElement before,JsonElement after,string path="")
 {
  var differences=new List<string>();if(before.ValueKind!=after.ValueKind){differences.Add(path);return differences;}
  if(before.ValueKind==JsonValueKind.Object)
  {
   var old=before.EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value,StringComparer.Ordinal);var current=after.EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value,StringComparer.Ordinal);
   foreach(var key in old.Keys.Union(current.Keys,StringComparer.Ordinal))if(!old.ContainsKey(key)||!current.ContainsKey(key))differences.Add(path+"/"+Escape(key));else differences.AddRange(Differences(old[key],current[key],path+"/"+Escape(key)));
  }
  else if(before.ValueKind==JsonValueKind.Array){if(before.GetArrayLength()!=after.GetArrayLength()){differences.Add(path);return differences;}for(var i=0;i<before.GetArrayLength();i++)differences.AddRange(Differences(before[i],after[i],path+"/"+i));}
  else if(before.ValueKind==JsonValueKind.String?before.GetString()!=after.GetString():before.GetRawText()!=after.GetRawText())differences.Add(path);
  return differences;
 }
 public static void VerifyExpected(byte[] oldExpected,byte[] newExpected,string oldCaseSha,string newCaseSha)
 {
  if(oldExpected.Length>4*1024*1024||newExpected.Length>4*1024*1024)throw new InvalidDataException("Expected byte bound.");using var before=JsonDocument.Parse(oldExpected);using var after=JsonDocument.Parse(newExpected);
  if(before.RootElement.GetProperty("caseSha256").GetString()!=oldCaseSha||after.RootElement.GetProperty("caseSha256").GetString()!=newCaseSha||!Differences(before.RootElement,after.RootElement).SequenceEqual(new[]{"/caseSha256"}))throw new InvalidDataException("Preauthored outcomes changed or raw case hash not exact.");
 }
}
