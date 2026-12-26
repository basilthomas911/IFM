using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
namespace Ifm.SnapshotOfflineVerification;
public static class BoundedVerifierProcess
{
 sealed class BoundedFile:Stream
 {
  readonly FileStream output;readonly long maximum;long count;
  public BoundedFile(string path,long maximum){this.maximum=maximum;output=new(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);}
  public override void Write(byte[] bytes,int offset,int length){if(length>maximum-count)throw new IOException("SP10.OFFLINE.LOG_BOUND");output.Write(bytes,offset,length);count+=length;}
  public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes,CancellationToken token=default){if(bytes.Length>maximum-count)throw new IOException("SP10.OFFLINE.LOG_BOUND");count+=bytes.Length;return output.WriteAsync(bytes,token);}
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>count;public override long Position{get=>count;set=>throw new NotSupportedException();}public override void Flush()=>output.Flush();public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();protected override void Dispose(bool disposing){if(disposing)output.Dispose();base.Dispose(disposing);}
 }
 public static int Run(string image,string[] arguments,string stdout,string stderr,int physicalSeconds,long logBytes)
 {
  if(physicalSeconds<1||physicalSeconds>86400||logBytes<1||logBytes>16777216)throw new ArgumentException("SP10.OFFLINE.PROCESS_LIMITS");
  using var process=new Process();process.StartInfo=new(image){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in arguments)process.StartInfo.ArgumentList.Add(arg);
  using var output=new BoundedFile(stdout,logBytes);using var error=new BoundedFile(stderr,logBytes);
  if(!process.Start())throw new IOException("SP10.OFFLINE.CONTROLLER_START");var identity=process.StartTime.ToUniversalTime().Ticks;
  var outTask=process.StandardOutput.BaseStream.CopyToAsync(output);var errTask=process.StandardError.BaseStream.CopyToAsync(error);var all=Task.WhenAll(process.WaitForExitAsync(),outTask,errTask);
  try{all.WaitAsync(TimeSpan.FromSeconds(physicalSeconds)).GetAwaiter().GetResult();return process.ExitCode;}
  finally{
   if(!process.HasExited){if(process.StartTime.ToUniversalTime().Ticks!=identity)throw new IOException("SP10.OFFLINE.CONTROLLER_IDENTITY");process.Kill(true);if(!process.WaitForExit(15000))throw new IOException("SP10.OFFLINE.CONTROLLER_JOIN");}
   try{Task.WhenAll(outTask,errTask).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();}catch when(all.IsFaulted){}
  }
 }
}
