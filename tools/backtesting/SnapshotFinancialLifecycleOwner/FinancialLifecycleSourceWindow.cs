using System.Buffers.Binary;
using System.Text.Json;
using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotFinancialLifecycleLaunch;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleOwner;

public sealed record FinancialLifecycleSourceWindow(DateTimeOffset AdmissionUtc,DateTimeOffset EndExclusiveUtc,
 WorkerPinnedFile OriginalRawSource,int OriginalRecordCount,long MaximumAvailabilityNs);
public static class FinancialLifecycleSourceWindows
{
 public static FinancialLifecycleSourceWindow Read(FinancialPretradeStaticInputs data)
 {
  var mapping=FinancialLifecycleLaunchRules.Read<JsonElement>(data.NativeMappingInvocation,1048576);
  var request=mapping.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>(WorkerV2Files.Json)
   ??throw new InvalidDataException("FINANCIAL.LIFECYCLE.ORIGINAL_SOURCE_REQUIRED");
  var pin=new WorkerPinnedFile(request.Archive.Path,request.Archive.Bytes,request.Archive.Sha256);
  WorkerV2Files.Verify(pin);var raw=WorkerV2Files.Read(pin.Path,1048576);
  // Same bounded DBN3 MBP10 layout used by FinancialPretradeInvocationAuthor.
  if(raw.Length<128||raw[0]!=68||raw[1]!=66||raw[2]!=78||raw[3]!=3||
   BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4,4))+8!=128||(raw.Length-128)%368!=0)
   throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_DBN3_MBP10_REQUIRED");
  long maximum=0;var count=0;
  for(var at=128;at<raw.Length;at+=368)
  {
   var record=raw.AsSpan(at,368);
   if(record[0]*4!=368||record[1]!=10||++count>4096)throw new InvalidDataException("FINANCIAL.LIFECYCLE.ORIGINAL_RECORD_BOUND");
   var eventNs=BinaryPrimitives.ReadInt64LittleEndian(record[8..]);
   var receiveNs=BinaryPrimitives.ReadInt64LittleEndian(record[32..]);
   var available=Math.Max(eventNs,receiveNs);
   if(eventNs<=0||receiveNs<=0||available<maximum)throw new InvalidDataException("FINANCIAL.LIFECYCLE.ORIGINAL_AVAILABILITY_ORDER");
   maximum=available;
  }
  var start=request.InitialUtc.ToUniversalTime();
  var last=maximum>0?ReplayInputMerge.ClockInstant(maximum):throw new InvalidDataException("FINANCIAL.LIFECYCLE.EMPTY_SOURCE");
  if(start>=last||last>=request.EndExclusiveUtc.ToUniversalTime())throw new InvalidDataException("FINANCIAL.LIFECYCLE.DECLARED_SOURCE_WINDOW_REQUIRED");
  return new(start,last.AddTicks(1),pin,count,maximum);
 }
}
