using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeFeedOwner;
/// <summary>Three normal seed reads over the existing qualified archive owner. Other Host operations,
/// including financial/recovery operations, retain explicit NoCoverage.</summary>
public sealed class NativeReadOnlySeedHost:ReplayHostServicesBase,IReplayClockBinding
{
 readonly ReplaySeedHostServices actual;
 public TimeProvider BusinessClock{get;}
 public NativeReadOnlySeedHost(ReplaySeedHostServices actual,ReplayTimeProvider clock)
 {
  ArgumentNullException.ThrowIfNull(actual);ArgumentNullException.ThrowIfNull(clock);
  if(!ReferenceEquals(((IReplayClockBinding)actual).BusinessClock,clock))throw new InvalidDataException("FEED.HISTORY.EXACT_ORIGINAL_CLOCK_REQUIRED");
  this.actual=actual;BusinessClock=clock;
 }
 public override Task<FuturesTradeSessionBarReadModel[]> ReadEmaSeedBarsAsync(string contractId,TimeFrameType frame,int count,CancellationToken token=default)
  =>actual.ReadEmaSeedBarsAsync(contractId,frame,count,token);
 public override Task<FuturesTradeSessionBarReadModel[]> ReadIndicatorSeedBarsAsync(string contractId,TimeFrameType frame,CancellationToken token=default)
  =>actual.ReadIndicatorSeedBarsAsync(contractId,frame,token);
 public override Task<FuturesTradeSessionBarReadModel[]> ReadFiveMinuteSeedBarsAsync(string contractId,CancellationToken token=default)
  =>actual.ReadFiveMinuteSeedBarsAsync(contractId,token);
}
