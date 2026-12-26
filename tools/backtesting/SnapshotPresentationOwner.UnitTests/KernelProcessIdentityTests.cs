using System.Diagnostics;
using System.Security.Cryptography;
using Ifm.Sp17ProcessIdentity;
namespace SnapshotPresentationOwner.UnitTests;
public class KernelProcessIdentityTests
{
 static string Fixture(){var r=new DirectoryInfo(AppContext.BaseDirectory);while(!Directory.Exists(Path.Combine(r.FullName,".artifacts/sp11a/identity-requalification-exit-child-20261219T2100475282491Z")))r=r.Parent??throw new DirectoryNotFoundException();return Path.Combine(r.FullName,".artifacts/sp11a/identity-requalification-exit-child-20261219T2100475282491Z/SnapshotExitChildProbe.exe");}
 static string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
 [Theory][InlineData(0,false)][InlineData(2,false)][InlineData(0,true)][InlineData(2,true)]public async Task ActualHandleCapturesBeforeExitAndRejectsUnobservableExitedImage(int exit,bool captureAfterExit){
  var image=Fixture();var marker=Path.Combine(Path.GetTempPath(),"ifm-identity-marker-"+Guid.NewGuid().ToString("N"));var start=new ProcessStartInfo(image){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add(marker);start.ArgumentList.Add(exit.ToString());using var p=Process.Start(start)!;
  try{if(captureAfterExit){await p.WaitForExitAsync();Assert.Throws<System.ComponentModel.Win32Exception>(()=>PresentationProcessIdentityCapture.Capture(p,image,Hash(image),1000,default));Assert.Equal(exit,p.ExitCode);return;}var actual=PresentationProcessIdentityCapture.Capture(p,image,Hash(image),1000,default);Assert.Equal(p.Id,actual.ProcessId);Assert.Equal(Path.GetFullPath(image),actual.Image,StringComparer.OrdinalIgnoreCase);Assert.Equal(Hash(image),actual.ImageSha256);Assert.True(actual.StartedUtcTicks>0);Assert.True(actual.Attempts>=1);await p.WaitForExitAsync();Assert.Equal(exit,p.ExitCode);Assert.Equal(Hash(image),actual.ImageSha256);}finally{if(!p.HasExited)await p.WaitForExitAsync();File.Delete(marker);}
 }
 [Theory][InlineData(true)][InlineData(false)]public async Task WrongImageOrHashIsRejectedWithoutGuessingIdentity(bool wrongPath){var image=Fixture();var marker=Path.Combine(Path.GetTempPath(),"ifm-identity-negative-"+Guid.NewGuid().ToString("N"));var start=new ProcessStartInfo(image){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add(marker);start.ArgumentList.Add("0");using var p=Process.Start(start)!;try{Assert.Throws<InvalidDataException>(()=>PresentationProcessIdentityCapture.Capture(p,wrongPath?Path.ChangeExtension(image,".dll"):image,wrongPath?Hash(image):new('b',64),1000,default));}finally{await p.WaitForExitAsync();File.Delete(marker);}}
 [Fact]public void UnboundedWaitOrCanceledObservationCannotStartIdentityWork(){using var p=new Process();Assert.Throws<InvalidDataException>(()=>PresentationProcessIdentityCapture.Capture(p,Fixture(),new('a',64),5001,default));using var c=new CancellationTokenSource();c.Cancel();Assert.Throws<OperationCanceledException>(()=>PresentationProcessIdentityCapture.Capture(p,Fixture(),new('a',64),1,c.Token));}
}
