using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed record CaseRestoreReadbackMeasurement(long DecodedBytes,long LogicalReadBatches,long PhysicalElapsedNanoseconds);
/// <summary>Consumes every decoded byte using bounded logical reads; fences before and after each awaited batch.</summary>
public static class CaseRestoreReadback
{
 public const int LogicalReadBytes=262144;
 public static async Task<CaseRestoreReadbackMeasurement> DrainAsync(Stream decoded,Action ownerFence,CancellationToken token,long maximumBytes=8589934592L)
 {
  ArgumentNullException.ThrowIfNull(decoded);ArgumentNullException.ThrowIfNull(ownerFence);if(maximumBytes is <1 or >8589934592L)throw new ArgumentOutOfRangeException(nameof(maximumBytes));
  var began=Stopwatch.GetTimestamp();var buffer=new byte[LogicalReadBytes];long count=0,batches=0;
  while(true){ownerFence();var read=await decoded.ReadAtLeastAsync(buffer,buffer.Length,throwOnEndOfStream:false,cancellationToken:token).ConfigureAwait(false);ownerFence();if(read==0)break;count=checked(count+read);if(count>maximumBytes)throw new InvalidDataException("RESOURCE.RETIRE.RESTORE_READBACK_BOUND");batches++;}
  return new(count,batches,checked(Stopwatch.GetElapsedTime(began).Ticks*100));
 }
}
