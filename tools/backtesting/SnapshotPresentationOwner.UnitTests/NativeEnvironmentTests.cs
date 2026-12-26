using System.Diagnostics;
using Ifm.SnapshotPresentationOwner;
namespace SnapshotPresentationOwner.UnitTests;
public class NativeEnvironmentTests
{
 [Fact]public void NativeLocalAndRoamingAppDataUseOnlyFreshOwnedPaths(){var parent=Path.GetFullPath(Path.GetTempPath());var root=Path.Combine(parent,"ifm-ui-profile-"+Guid.NewGuid().ToString("N"));try{Directory.CreateDirectory(root);var p=new ProcessStartInfo();p.Environment["LOCALAPPDATA"]="ForbiddenOldProfile";p.Environment["APPDATA"]="ForbiddenOldProfile";PresentationNativeEnvironment.ConfigureOwnedProfile(p,root);foreach(var key in new[]{"LOCALAPPDATA","APPDATA"}){Assert.StartsWith(root+Path.DirectorySeparatorChar,p.Environment[key]);Assert.True(Directory.Exists(p.Environment[key]));Assert.DoesNotContain("ForbiddenOldProfile",p.Environment[key]);}}finally{if(!Path.GetFullPath(root).StartsWith(parent,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();if(Directory.Exists(root))Directory.Delete(root,true);}}
 [Fact]public void RelativeProfileRootCannotSelectExistingUserEnvironment()=>Assert.Throws<InvalidDataException>(()=>PresentationNativeEnvironment.ConfigureOwnedProfile(new(),"relative-profile"));
}
