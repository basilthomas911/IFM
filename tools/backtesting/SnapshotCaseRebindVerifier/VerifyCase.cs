using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotCaseRebindVerifier;
public static partial class RebindVerifier
{
 public static RebindCaseProof Verify(byte[] oldBytes,byte[] newBytes,CompiledOwner oldOwner,CompiledOwner newOwner)
 {
  if(oldBytes.Length>CaseLimits.MaxBytes||newBytes.Length>CaseLimits.MaxBytes||oldOwner==newOwner)throw new InvalidDataException("Case/owner byte or version bound.");
  using var before=JsonDocument.Parse(oldBytes,new(){MaxDepth=128});using var after=JsonDocument.Parse(newBytes,new(){MaxDepth=128});
  var oldCase=before.RootElement.Deserialize<EsDailySnapshotCase>(Json)??throw new InvalidDataException("Old case absent.");var newCase=after.RootElement.Deserialize<EsDailySnapshotCase>(Json)??throw new InvalidDataException("New case absent.");
  if(oldCase.Snapshots.IsDefaultOrEmpty||newCase.Snapshots.Length!=oldCase.Snapshots.Length||newCase.Snapshots.Length>1024)throw new InvalidDataException("Exact snapshot roster required.");
  var allowed=new HashSet<string>(StringComparer.Ordinal){"/contentHash"};
  for(var i=0;i<oldCase.Snapshots.Length;i++)
  {
   var prefix="/snapshots/"+i;
   foreach(var ext in new[]{Market,Protection})foreach(var field in new[]{"implementationMvid","implementationSha256"})allowed.Add(prefix+"/extensions/"+Escape(ext)+"/value/"+field+"/value");
   allowed.Add(prefix+"/extensions/"+Escape(Protection)+"/value/contentHash/value");allowed.Add(prefix+"/snapshotHash");
  }
  var differences=Differences(before.RootElement,after.RootElement);var denied=differences.Where(p=>!allowed.Contains(p)).ToArray();if(denied.Length!=0)throw new InvalidDataException("Unlisted case change: "+string.Join(", ",denied.Take(8)));
  if(differences.Count!=allowed.Count||!allowed.SetEquals(differences))throw new InvalidDataException("Every declared owner/hash field must update exactly once; partial/stale owner version.");
  for(var i=0;i<oldCase.Snapshots.Length;i++){Snapshot(oldCase.Snapshots[i],oldOwner);Snapshot(newCase.Snapshots[i],newOwner);}
  if(CaseHash(oldCase)!=oldCase.ContentHash||CaseHash(newCase)!=newCase.ContentHash)throw new InvalidDataException("Case canonical content hash conflict.");
  var groups=ImmutableArray.CreateBuilder<RebindGroupHash>();
  foreach(var group in oldCase.Snapshots.GroupBy(s=>s.Identity.GroupId))
  {
   var peers=group.OrderBy(s=>s.Identity.StrategyCode).ToArray();var rebound=newCase.Snapshots.Where(s=>s.Identity.GroupId==group.Key).OrderBy(s=>s.Identity.StrategyCode).ToArray();
   if(peers.Length!=4||!peers.Select(s=>s.Identity.StrategyCode).SequenceEqual(Enum.GetValues<EsDailyStrategyCode>())||rebound.Length!=4)throw new InvalidDataException("Exact four-target canonical source group required.");groups.Add(new(group.Key,GroupHash(peers),GroupHash(rebound),4));
  }
  return new(Hash(oldBytes),Hash(newBytes),oldCase.CaseId,oldCase.ContentHash,newCase.ContentHash,oldCase.Snapshots.Length,differences.Order(StringComparer.Ordinal).ToImmutableArray(),groups.ToImmutable());
 }
 static void Snapshot(EsDailyStrategySnapshot snapshot,CompiledOwner owner)
 {
  _=EsDailySnapshotWire.Deserialize(JsonSerializer.SerializeToUtf8Bytes(snapshot,Json),Limits);if(snapshot.SnapshotHash!=EsDailySnapshotWire.Hash(snapshot,Limits))throw new InvalidDataException("Snapshot canonical hash conflict.");
  var fields=(snapshot.Extensions[Market] as EsDailyCanonicalValue.Map)?.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal)??throw new InvalidDataException("Market policy map absent.");
  string Text(string key)=>fields[key] is EsDailyCanonicalValue.String value?value.Value:throw new InvalidDataException("Market policy string absent.");
  if(Text("provenanceKind")!="CodeOwned"||Text("policyId")!="DailyFuturesGate.v3"||Text("implementationSha256")!=owner.Sha256||Text("implementationMvid")!=owner.Mvid.ToString("D"))throw new InvalidDataException("Exact actual compiled market owner mismatch.");
  var recipe=EsDailyProtectionConstructionRecipeCodec.Read(snapshot.Extensions[Protection],Limits);if(recipe.ImplementationSha256!=owner.Sha256||recipe.ImplementationMvid!=owner.Mvid||recipe.StrategyCode!=snapshot.Identity.StrategyCode||recipe.ConfigurationSha256!=snapshot.Configuration.Value?.ContentSha256.Value)throw new InvalidDataException("Exact actual protection owner/configuration mismatch.");
 }
}
