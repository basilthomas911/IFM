using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesTickData.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesTickData.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesTickData.Query.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Query.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Query.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
namespace Ifm.SnapshotNativeCoreSources;

/// <summary>Explicit normal source-family subset for the existing ActorRuntimeStartup. No strategy,
/// portfolio, broker, options, ES/VX display or research actor is implicitly added by assembly scanning.
/// Installing this registry is a distinct closed profile composition step, not evidence of startup.</summary>
public interface INativeFeedSourceActorRegistry:IActorRegistry { Type[] ImplementationTypes{get;} void RequireExact(IActorRegistry actuallyResolved); }
public sealed class NativeFeedSourceActorRegistry:INativeFeedSourceActorRegistry
{
 public const string Version="IFM.SP16.NormalSourceActorFamily.v2";
 static readonly Type[] family=[typeof(TickAggregationRealtimeActor),
  typeof(FuturesTickDataCommandActor),typeof(FuturesTickDataEventActor),typeof(FuturesTickDataQueryActor),
  typeof(FuturesTradeSessionBarSignalCommandActor),typeof(FuturesTradeSessionBarSignalEventActor),typeof(FuturesTradeSessionBarSignalRealtimeActor),
  typeof(FuturesEmaSignalCommandActor),typeof(FuturesEmaSignalEventActor),typeof(FuturesEmaSignalRealtimeActor),
  typeof(FuturesAtrSignalCommandActor),typeof(FuturesAtrSignalEventActor),typeof(FuturesAtrSignalQueryActor),typeof(FuturesAtrSignalRealtimeActor),
  typeof(FuturesItiSignalCommandActor),typeof(FuturesItiSignalEventActor),typeof(FuturesItiSignalQueryActor),typeof(FuturesItiSignalRealtimeActor)];
 public Type[] ImplementationTypes=>(Type[])family.Clone();
 public Type[] ActorTypes=>family.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
 public void RequireExact(IActorRegistry actuallyResolved)
 {
  // The actual supervisor's resolver must resolve this exact finite registry, not an independently
  // supplied list which can gain actors after this inspection.
  if(!ReferenceEquals(actuallyResolved,this)||!actuallyResolved.ActorTypes.SequenceEqual(ActorTypes))
   throw new InvalidOperationException("FEED.ACTOR.SOURCE_FAMILY_REGISTRY_MISMATCH");
 }
}
