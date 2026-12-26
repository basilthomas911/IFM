#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
namespace Ifm.Sp12RootConsoleV2
{
 public sealed class CaptureEvidence
 {
  public long TotalBytes { get; set; }
  public long CapturedBytes { get; set; }
  public bool EofObserved { get; set; }
  public bool Overflow { get; set; }
  public string FullStreamSha256 { get; set; }=string.Empty;
  public string? FailureCategory { get; set; }
 }
 public sealed class CaptureBudget
 {
  long remaining;int overflow;
  public CaptureBudget(long maximum){if(maximum<1||maximum>1048576)throw new ArgumentOutOfRangeException(nameof(maximum));remaining=maximum;}
  public bool Overflow {get{return Volatile.Read(ref overflow)!=0;}}
  internal int Reserve(int count){long observed;while(true){observed=Interlocked.Read(ref remaining);var retain=(int)Math.Min(observed,count);if(Interlocked.CompareExchange(ref remaining,observed-retain,observed)==observed){if(retain<count)Interlocked.Exchange(ref overflow,1);return retain;}}}
 }
 /// <summary>Qualified normal-owner pattern: fixed buffer, finite shared retention, complete hash and explicit EOF/join.</summary>
 public sealed class Capture
 {
  readonly Stream input;readonly CancellationTokenSource stop=new CancellationTokenSource();
  public Task<CaptureEvidence> Completion {get;private set;}
  public Capture(Stream input,string path,CaptureBudget budget){this.input=input;Completion=DrainAsync(input,path,budget,stop.Token);}
  public void CancelAndCloseInput(){stop.Cancel();try{input.Dispose();}catch(ObjectDisposedException){}}
  static async Task<CaptureEvidence> DrainAsync(Stream input,string path,CaptureBudget budget,CancellationToken cancellation)
  {
   var result=new CaptureEvidence();var buffer=new byte[4096];using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
   {
    try{
     using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,true)){
      while(true){int count=await input.ReadAsync(buffer,0,buffer.Length,cancellation).ConfigureAwait(false);if(count==0){result.EofObserved=true;break;}result.TotalBytes=checked(result.TotalBytes+count);hash.AppendData(buffer,0,count);int retain=budget.Reserve(count);if(retain<count)result.Overflow=true;if(retain>0){await output.WriteAsync(buffer,0,retain,cancellation).ConfigureAwait(false);result.CapturedBytes+=retain;}}
      await output.FlushAsync(cancellation).ConfigureAwait(false);
     }
    }catch(Exception error){result.FailureCategory=error.GetType().Name;}
    result.FullStreamSha256=BitConverter.ToString(hash.GetHashAndReset()).Replace("-","").ToLowerInvariant();return result;
   }
  }
 }
}
