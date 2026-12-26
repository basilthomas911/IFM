using Ifm.SnapshotNormalQualification;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotPreparationController;
public sealed record PreparationConsoleCaptureEvidence(long TotalBytes,long CapturedBytes,bool Overflow,string FullStreamSha256,bool EofObserved);
/// <summary>Overflow fails admission but continues bounded draining until EOF or owned cancellation.</summary>
public static class PreparationConsoleCapture
{
 public static async Task<PreparationConsoleCaptureEvidence> DrainAsync(StreamReader stream,string path,AttemptSupervisor owner,CancellationToken cancellation)
 {
  await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,true);
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var bytes=new byte[4096];long total=0,captured=0;bool overflow=false;
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellation,owner.CleanupToken);
  while(true)
  {
   var read=stream.BaseStream.ReadAsync(bytes.AsMemory(),linked.Token).AsTask();owner.TrackEstablishedEffect(read);int count;
   // A quiet pipe is not application inactivity. The actual read remains owned until
   // EOF or original cancellation/cleanup; original attempt/phase/no-progress watchdogs
   // remain authoritative and byte overflow still seals admission while draining.
   count=await read.ConfigureAwait(false);
   if(count==0)break;
   total=checked(total+count);hash.AppendData(bytes.AsSpan(0,count));
   var retain=(int)Math.Min(count,1048576-captured);if(retain>0){await file.WriteAsync(bytes.AsMemory(0,retain),linked.Token);captured+=retain;}
   if(total>1048576&&!overflow){overflow=true;owner.FailResource("NORMAL.OWNER.CONSOLE_BYTES_EXCEEDED");}
  }
  await file.FlushAsync(linked.Token);return new(total,captured,overflow,Convert.ToHexStringLower(hash.GetHashAndReset()),true);
 }
}
