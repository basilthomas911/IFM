using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.Interop;

namespace IFM.Qualification.EsDailyLiveSource;

/// <summary>Pairs the requested timestamp with the existing native replay-capable
/// Trades lane. SessionVolume selects that transport lane; it starts no business owner.</summary>
internal sealed record LiveTradeReplaySubscription(DatabentoFeedOptions Options,TickerSubscription Subscription)
{
 public static LiveTradeReplaySubscription ColdCapture(string rawSymbol,long startNs)=>Create(rawSymbol,startNs,false);
 public static LiveTradeReplaySubscription LiveObservation(string rawSymbol,long startNs)=>Create(rawSymbol,startNs,true);
 static LiveTradeReplaySubscription Create(string rawSymbol,long startNs,bool includeQuotes)
 {
  if(string.IsNullOrWhiteSpace(rawSymbol)||startNs<=0)throw new InvalidDataException("LIVE.EXPLICIT_REPLAY_SUBSCRIPTION_REQUIRED");
  var options=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3")with{
   DataSource=FeedDataSourceMode.DatabentoLive,CpuAffinity=new(){Mode=CpuAffinityMode.Unpinned,RequirePerformanceCore=false},
   ThreadPriority=new(),Memory=new(){LockRingMemory=false},GarbageCollection=new(){EnableSustainedLowLatency=false},
   Numa=new(){Mode=NumaLocalityMode.Disabled},CoreIsolation=new(){Mode=FeedCoreIsolationMode.PinnedOnly},
   TradeReplayStartTimestampNanoseconds=checked((ulong)startNs),StatisticsReplayStartTimestampNanoseconds=0};
  // The native adapter deliberately leaves plain Trade subscriptions live-only.
  // Trade|SessionVolume selects one Trades subscription carrying startNs and its
  // genuine ReplayCompleted marker, rather than a duplicate live/replay pair.
  var kinds=MarketDataKinds.Trade|MarketDataKinds.SessionVolume;
  if(includeQuotes)kinds|=MarketDataKinds.Quote;
  return new(options,new(rawSymbol,DatabentoInputSymbology.RawSymbol,kinds));
 }
}
