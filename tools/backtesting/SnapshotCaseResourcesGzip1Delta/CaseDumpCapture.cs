using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed record CaseDumpCopyMeasurement(long CopiedBytes,long LogicalReadBatches,long LogicalWriteBatches,long ReadNanoseconds,long WriteNanoseconds,long PhysicalElapsedNanoseconds);
/// <summary>Exact dump bytes, bounded logical batches; fresh fences around EVERY awaited read/write.
/// Caller retains process, flush, hash, deadline and original-file ownership.</summary>
public static class CaseDumpCapture
{
 public const int LogicalReadBytes=CaseRestoreReadback.LogicalReadBytes;
 public const long MaximumDumpBytes=2147483648L;
 public static async Task<CaseDumpCopyMeasurement> CopyAsync(Stream source,Stream destination,Action ownerFence,CancellationToken token,long maximumBytes=MaximumDumpBytes)
 {
  ArgumentNullException.ThrowIfNull(source);ArgumentNullException.ThrowIfNull(destination);ArgumentNullException.ThrowIfNull(ownerFence);if(maximumBytes is <1 or >MaximumDumpBytes)throw new ArgumentOutOfRangeException(nameof(maximumBytes));
  var started=Stopwatch.GetTimestamp();var buffer=new byte[LogicalReadBytes];long bytes=0,reads=0,writes=0,readNs=0,writeNs=0;
  while(true)
  {
   token.ThrowIfCancellationRequested();ownerFence();var at=Stopwatch.GetTimestamp();var count=await source.ReadAtLeastAsync(buffer,buffer.Length,throwOnEndOfStream:false,cancellationToken:token).ConfigureAwait(false);readNs=checked(readNs+Stopwatch.GetElapsedTime(at).Ticks*100);ownerFence();
   if(count==0)break;
   reads++;var next=checked(bytes+count);if(next>maximumBytes)throw new InvalidDataException("RESOURCE.RETIRE.COMPLETE_DUMP_BOUND");
   token.ThrowIfCancellationRequested();ownerFence();at=Stopwatch.GetTimestamp();await destination.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);writeNs=checked(writeNs+Stopwatch.GetElapsedTime(at).Ticks*100);ownerFence();writes++;bytes=next;
  }
  return new(bytes,reads,writes,readNs,writeNs,checked(Stopwatch.GetElapsedTime(started).Ticks*100));
 }
}
