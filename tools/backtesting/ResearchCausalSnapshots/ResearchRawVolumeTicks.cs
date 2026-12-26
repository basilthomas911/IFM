namespace Ifm.ResearchCausalSnapshots;
/// <summary>Observed aligned raw12/volume16 tuple. Provider receive/sequence are absent, never replaced with row/event time.</summary>
public sealed record ResearchRawVolumeTick(long OriginalRow,long EventNs,decimal Price,uint Size,long? ProviderReceiveNs=null,long? ProviderSequence=null);
public static class ResearchRawVolumeTicks
{
 public static IEnumerable<ResearchRawVolumeTick> Read(Stream raw12,Stream volume16)
 {
  if(!raw12.CanSeek||!volume16.CanSeek||raw12.Position!=0||raw12.Length%12!=0||volume16.Length%16!=0)throw new InvalidDataException("RESEARCH.RAW_VOLUME.EXACT_FORMAT_REQUIRED");
  using var raw=new BinaryReader(raw12,System.Text.Encoding.UTF8,true);using var volume=new BinaryReader(volume16,System.Text.Encoding.UTF8,true);long row=0,last=0;
  if(raw12.Length==0)yield break;var firstNs=raw.ReadInt64();raw12.Position=0;long lo=0,hi=volume16.Length/16;while(lo<hi){var mid=lo+(hi-lo)/2;volume16.Position=mid*16;if(volume.ReadInt64()<firstNs)lo=mid+1;else hi=mid;}volume16.Position=lo*16;
  while(raw12.Position<raw12.Length){var ns=raw.ReadInt64();var q=raw.ReadInt32();if(ns<=0||ns<last||q<=0||volume16.Length-volume16.Position<16)throw new InvalidDataException("RESEARCH.RAW_VOLUME.MISSING_OR_INVALID_SOURCE");var volumeNs=volume.ReadInt64();var volumePrice=volume.ReadInt32();var size=volume.ReadUInt32();if(volumeNs!=ns||volumePrice!=q||size==0)throw new InvalidDataException("RESEARCH.RAW_VOLUME.ORIGINAL_TUPLE_ALIGNMENT_REQUIRED");last=ns;yield return new(++row,ns,q/4m,size);}
 }
}
