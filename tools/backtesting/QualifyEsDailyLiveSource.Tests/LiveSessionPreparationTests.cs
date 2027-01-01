using System.Security.Cryptography;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using Xunit;
public sealed class LiveSessionPreparationTests
{
 static readonly DateTimeOffset Now=new(2026,12,31,14,31,0,TimeSpan.Zero);
 static long Ns(DateTimeOffset value)=>(value.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 static LiveSessionPreparationManifest Manifest(){var p=new LivePreparationArtifact("X:\\UnitOnly\\facts.mpk",new string('0',64),"UnitOnly","UnitOnly");return new(LivePreparedSession.Version,"ES20270319","ESH7",1,42,new(2026,12,31),Guid.NewGuid(),Guid.NewGuid(),"IN04.UnitOnly","UnitOnly",Ns(Now.AddSeconds(-1)),Ns(Now.AddMinutes(1)),p,[p,p,p,p],p,[p],[p],[p],p,p);}
 [Fact] public void Current_header_is_accepted_without_claiming_any_live_observation(){LivePreparedSession.ValidateManifest(Manifest(),Now);}
 [Fact] public void Historical_date_cannot_be_relabelled_current(){Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{SessionDate=new(2026,11,9)},Now));}
 [Fact] public void Future_capture_and_expired_preparation_are_rejected(){Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{CapturedAtNs=Ns(Now.AddSeconds(1))},Now));Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{ValidUntilNs=Ns(Now.AddSeconds(-1))},Now));}
 [Fact] public void Unresolved_current_instrument_is_rejected(){Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{PublisherId=0},Now));Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{InstrumentId=0},Now));}
 [Fact] public void Empty_prefix_or_missing_original_receipts_are_rejected(){Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{PrefixCommandChunks=[]},Now));Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{EmaPublications=[]},Now));Assert.Throws<InvalidDataException>(()=>LivePreparedSession.ValidateManifest(Manifest() with{AtrPublications=[]},Now));}
 [Fact] public void Cold_binary_roundtrip_preserves_unverified_start_and_rejects_tampering()
 {var path=Path.Combine(Path.GetTempPath(),"ifm-live-preparation-unit-"+Guid.NewGuid().ToString("N")+".mpk");try{var original=new LivePrefixTrade(1,123456789,123456790,25,7469.50m,3,Guid.NewGuid(),-1,false);var bytes=EsDailyBinaryAuditCodec.Encode(original);File.WriteAllBytes(path,bytes);var pin=new LivePreparationArtifact(path,Convert.ToHexStringLower(SHA256.HashData(bytes)),"UnitOnly","UnitOnly");Assert.Equal(original,LivePreparedSession.Read<LivePrefixTrade>(pin));Assert.False(LivePreparedSession.Read<LivePrefixTrade>(pin).VerifiedEpochStart);bytes[^1]^=1;File.WriteAllBytes(path,bytes);Assert.Throws<InvalidDataException>(()=>LivePreparedSession.Read<LivePrefixTrade>(pin));}finally{File.Delete(path);}}
 [Fact] public void Artifact_source_identity_is_required_even_with_a_hash(){Assert.Throws<InvalidDataException>(()=>LivePreparedSession.Read<LivePrefixTrade>(new("X:\\UnitOnly\\not-read.mpk",new string('0',64),"","")));}
}
