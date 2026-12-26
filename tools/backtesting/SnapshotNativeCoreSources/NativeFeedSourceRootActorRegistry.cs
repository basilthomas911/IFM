using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor;
using TomasAI.IFM.Domain.MarketData.Query.Actor;
using TomasAI.IFM.Domain.MarketData.EconomicCalendar.Query.Actor;
using TomasAI.IFM.Domain.MarketData.DownloadLog.Query.Actor;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
namespace Ifm.SnapshotNativeCoreSources;
/// <summary>The eighteen normal source actors plus only the five readonly owning-query endpoints
/// actually called by normal policy/reference/calendar preparation. No import/financial actor is added.</summary>
public sealed class NativeFeedSourceRootActorRegistry:INativeFeedSourceActorRegistry
{
 public const string Version="IFM.SP16.NormalSourceAndPreparationQueries.v2";
 readonly Type[] family=[..new NativeFeedSourceActorRegistry().ImplementationTypes,typeof(FuturesContractQueryActor),typeof(MarketDataQueryActor),
  typeof(EconomicCalendarQueryActor),typeof(DownloadLogQueryActor),typeof(ParameterSetQueryActor)];
 public Type[] ImplementationTypes=>(Type[])family.Clone();
 public Type[] ActorTypes=>family.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
 public void RequireExact(IActorRegistry actuallyResolved)
 {if(!ReferenceEquals(actuallyResolved,this)||!actuallyResolved.ActorTypes.SequenceEqual(ActorTypes))throw new InvalidOperationException("FEED.ACTOR.SOURCE_AND_READONLY_PREPARATION_REGISTRY_MISMATCH");}
}
