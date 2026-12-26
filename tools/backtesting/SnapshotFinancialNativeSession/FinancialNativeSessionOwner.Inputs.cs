using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotFinancialNativeSession;
public sealed partial class FinancialNativeSessionOwner
{
 async Task<ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>>> ReadActualOriginalsAsync(CancellationToken token)
 {
  static long Ns(DateTimeOffset utc)=>checked((utc.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  reader=ActualNative.ReadReplayMbp10RangeAsync(archive!.Input,request.Archive.Path,archive.Length,archive.Sha256,request.Dataset,request.Source.Source,
   new(Ns(request.InitialUtc),Ns(request.EndExclusiveUtc),request.Source.Instrument,request.Source.Publisher),TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.CleanupToken).GetAsyncEnumerator(token);
  var rows=ImmutableArray.CreateBuilder<ReplayScheduledInput<ReplayMarketFrame>>();ulong previous=0;long at=0;int prefix=0,business=0;
  while(await StartupIoAsync(ct=>pendingRead=reader.MoveNextAsync().AsTask(),token).ConfigureAwait(false))
  {
   var raw=reader.Current;if(raw.Ordinal<=previous||raw.Ordinal>long.MaxValue||raw.AvailableNs<at||raw.Sequence!=0||raw.Source!=request.Source.Source||
    raw.Instrument!=request.Source.Instrument||raw.Publisher!=request.Source.Publisher||raw.Warmup!=0||rows.Count>=recipe.MaximumRawFrames)
    throw new InvalidDataException("FINANCIAL.NATIVE.ORIGINAL_INPUT_ORDER_SCOPE_AND_BOUND");
   if(raw.AvailableNs<Ns(request.BusinessStartUtc)){if(++prefix>request.MaximumPrefixFrames)throw new InvalidDataException("FINANCIAL.NATIVE.PREFIX_BOUND");}
   else if(++business>request.MaximumBusinessFrames)throw new InvalidDataException("FINANCIAL.NATIVE.BUSINESS_BOUND");
   rows.Add(new(raw.AvailableNs,raw.EventNs,raw.ReceiveNs,request.Source.SourceId,checked((long)raw.Ordinal),ReplayInputPriority.MarketData,raw));previous=raw.Ordinal;at=raw.AvailableNs;
  }
  await StartupIoAsync(async ct=>{await reader.DisposeAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);return true;},token).ConfigureAwait(false);reader=null;
  if(prefix==0||business==0||rows[0].AvailabilityNs!=clock.GetTimestamp())
   throw new InvalidDataException("FINANCIAL.NATIVE.AUTHENTIC_PREFIX_AND_BUSINESS_REQUIRED");
  FinancialNativeSessionGuards.RequireOriginalMarker(recipe,rows.ToImmutable());
  return rows.ToImmutable();
 }
}
