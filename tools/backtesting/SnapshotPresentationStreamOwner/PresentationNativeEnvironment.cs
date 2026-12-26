using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public static class PresentationNativeEnvironment
{
 public static void ConfigureOwnedProfile(ProcessStartInfo start,string protocolRoot)
 {
  if(!Path.IsPathFullyQualified(protocolRoot))throw new InvalidDataException("PRESENTATION.NATIVE.OWNED_PROFILE_ROOT_REQUIRED");WorkerV2Files.RequireSafePath(protocolRoot);
  foreach(var item in new[]{("LOCALAPPDATA","native-localappdata"),("APPDATA","native-appdata")}){var path=Path.Combine(protocolRoot,item.Item2);WorkerV2Files.Within(protocolRoot,path);WorkerV2Files.RequireSafePath(path);Directory.CreateDirectory(path);start.Environment[item.Item1]=path;}
 }
}
