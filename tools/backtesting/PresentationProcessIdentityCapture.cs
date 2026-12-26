using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
namespace Ifm.Sp17ProcessIdentity
{
 public sealed class CapturedProcessIdentity
 {
  public int ProcessId{get;internal set;}public long StartedUtcTicks{get;internal set;}public string Image{get;internal set;}=string.Empty;public string ImageSha256{get;internal set;}=string.Empty;public int Attempts{get;internal set;}public long ElapsedTicks{get;internal set;}public long Frequency{get;internal set;}
 }
 /// <summary>Authenticates the actual retained CreateProcess handle immediately after launch.
 /// No Process.Path/module-list dependency, PID reopen, expected-path substitution or identity guess.</summary>
 public static class PresentationProcessIdentityCapture
 {
  public static CapturedProcessIdentity Capture(Process process,string expectedImage,string expectedSha256,int maximumMilliseconds,CancellationToken token)
  {
   if(!OperatingSystem.IsWindows()||maximumMilliseconds<1||maximumMilliseconds>5000||!Path.IsPathFullyQualified(expectedImage)||expectedSha256.Length!=64)throw new InvalidDataException("PRESENTATION.PROCESS.EXPLICIT_IDENTITY_BOUND");
   token.ThrowIfCancellationRequested();var timer=Stopwatch.StartNew();var handle=process.SafeHandle;int attempts=0,lastError=0;
   while(true){token.ThrowIfCancellationRequested();attempts++;var image=new StringBuilder(32768);uint size=(uint)image.Capacity;
    if(GetProcessTimes(handle,out var created,out _,out _,out _)&&QueryFullProcessImageName(handle,0,image,ref size)){
     var observed=Path.GetFullPath(image.ToString());if(!observed.Equals(Path.GetFullPath(expectedImage),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("PRESENTATION.PROCESS.AUTHENTIC_IMAGE_MISMATCH");
     using var file=new FileStream(observed,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan);if(file.Length<1||file.Length>134217728)throw new InvalidDataException("PRESENTATION.PROCESS.IMAGE_BYTE_BOUND");var hash=Convert.ToHexStringLower(SHA256.HashData(file));if(hash!=expectedSha256)throw new InvalidDataException("PRESENTATION.PROCESS.AUTHENTIC_IMAGE_HASH_MISMATCH");
     token.ThrowIfCancellationRequested();var pid=GetProcessId(handle);if(pid==0||pid!=process.Id)throw new InvalidDataException("PRESENTATION.PROCESS.ACTUAL_HANDLE_PID_MISMATCH");
     return new CapturedProcessIdentity{ProcessId=(int)pid,StartedUtcTicks=DateTime.FromFileTimeUtc(checked(((long)created.High<<32)|created.Low)).Ticks,Image=observed,ImageSha256=hash,Attempts=attempts,ElapsedTicks=timer.ElapsedTicks,Frequency=Stopwatch.Frequency};
    }
    lastError=Marshal.GetLastWin32Error();if(process.HasExited||timer.ElapsedMilliseconds>=maximumMilliseconds)throw new Win32Exception(lastError,"PRESENTATION.PROCESS.AUTHENTIC_IDENTITY_UNAVAILABLE; exited="+process.HasExited+"; attempts="+attempts);
    token.WaitHandle.WaitOne(Math.Min(10,Math.Max(1,maximumMilliseconds-(int)timer.ElapsedMilliseconds)));
   }
  }
  [StructLayout(LayoutKind.Sequential)]struct FileTime{public uint Low,High;}
  [DllImport("kernel32.dll",SetLastError=true)]static extern uint GetProcessId(SafeProcessHandle process);
  [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool GetProcessTimes(SafeProcessHandle process,out FileTime created,out FileTime exited,out FileTime kernel,out FileTime user);
  [DllImport("kernel32.dll",EntryPoint="QueryFullProcessImageNameW",CharSet=CharSet.Unicode,SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder image,ref uint size);
 }
}
