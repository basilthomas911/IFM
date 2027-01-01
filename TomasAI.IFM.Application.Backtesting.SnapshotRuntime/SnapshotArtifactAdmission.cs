using System.Text;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>Single technical artifact roster and qualification identity shared by preflight and launch materialization.</summary>
public static class SnapshotArtifactAdmission
{
 public static string ValidateAndIdentify(SnapshotPreflightArtifacts a)
 {
  void Check(WorkerPinnedFile pin,long bound){if(pin.Bytes is <1||pin.Bytes>bound)throw new InvalidDataException("SNAPSHOT.ARTIFACT.PIN_BOUND");WorkerV2Files.Verify(pin);}
  Check(a.Case,33554432);Check(a.Profile,1048576);Check(a.EffectPolicy,1048576);Check(a.Clock,1048576);Check(a.Package,16777216);
  var sources=a.SourceArtifacts.IsDefault?[]:a.SourceArtifacts.ToArray();if(sources.Length>128||sources.Select(p=>Path.GetFullPath(p.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=sources.Length||sources.Select(p=>p.Sha256).Distinct(StringComparer.Ordinal).Count()!=sources.Length)throw new InvalidDataException("SNAPSHOT.ARTIFACT.SOURCE_ROSTER");long total=0;foreach(var pin in sources){Check(pin,1048576);total=checked(total+pin.Bytes);if(total>33554432)throw new InvalidDataException("SNAPSHOT.ARTIFACT.SOURCE_BYTES");}
  var rows=new[]{"SnapshotArtifactAdmission.v1","Case:"+a.Case.Sha256,"Profile:"+a.Profile.Sha256,"EffectPolicy:"+a.EffectPolicy.Sha256,"Clock:"+a.Clock.Sha256,"Package:"+a.Package.Sha256}.Concat(sources.Select((p,i)=>"Source:"+i+":"+p.Sha256));return WorkerV2Files.Hash(Encoding.UTF8.GetBytes(string.Join("\n",rows)));
 }
}