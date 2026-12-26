using System.Security.Cryptography;
namespace Ifm.ResearchCausalSnapshots;
public sealed record ResearchRawVolumePlan(string PlanKey,ResearchPinnedInput Raw12,ResearchPinnedInput Volume16);
public sealed record ResearchRawVolumePlanProof(string PlanKey,long Rows,long FirstEventNs,long LastEventNs,ResearchPinnedInput Raw12,ResearchPinnedInput Volume16);
public static class ResearchRawVolumeVerification
{
 public static IReadOnlyList<ResearchRawVolumePlanProof> Verify(IReadOnlyList<ResearchRawVolumePlan> plans)
 {
  if(plans.Count is<1 or>1000||plans.Select(p=>p.PlanKey).Distinct(StringComparer.Ordinal).Count()!=plans.Count)throw new InvalidDataException("RESEARCH.RAW_VOLUME.EXPLICIT_ROSTER_REQUIRED");var leases=new Dictionary<string,(ResearchPinnedInput Pin,FileStream Stream)>(StringComparer.OrdinalIgnoreCase);
  FileStream Hold(ResearchPinnedInput p){if(leases.TryGetValue(p.Path,out var old)){if(old.Pin!=p)throw new InvalidDataException("RESEARCH.RAW_VOLUME.PIN_CONFLICT");old.Stream.Position=0;return old.Stream;}if(!Path.IsPathFullyQualified(p.Path)||p.Bytes<=0||p.Bytes>2_147_483_648L||p.Sha256 is not{Length:64}||!p.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("RESEARCH.RAW_VOLUME.FILE_PIN_REQUIRED");var f=new FileStream(p.Path,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20);try{if(f.Length!=p.Bytes||Convert.ToHexStringLower(SHA256.HashData(f))!=p.Sha256)throw new InvalidDataException("RESEARCH.RAW_VOLUME.FILE_PIN_CHANGED");f.Position=0;leases.Add(p.Path,(p,f));return f;}catch{f.Dispose();throw;}}
  try{var result=new List<ResearchRawVolumePlanProof>();foreach(var plan in plans){long rows=0,first=0,last=0;foreach(var tick in ResearchRawVolumeTicks.Read(Hold(plan.Raw12),Hold(plan.Volume16))){if(rows++==0)first=tick.EventNs;last=tick.EventNs;}if(rows==0)throw new InvalidDataException("RESEARCH.RAW_VOLUME.EMPTY_PLAN");result.Add(new(plan.PlanKey,rows,first,last,plan.Raw12,plan.Volume16));}return result;}finally{foreach(var held in leases.Values)held.Stream.Dispose();}
 }
}
