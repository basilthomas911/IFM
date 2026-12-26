using Ifm.SnapshotNativeCoreSources;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor;
namespace Ifm.SnapshotNativeNormalRoot;
internal sealed class NativeOriginalHistoryActorRegistry:INativeFeedSourceActorRegistry
{
 readonly Type[] family=[..new NativeFeedSourceRootActorRegistry().ImplementationTypes,typeof(EsDailyStrategySessionCommandActor),typeof(EsDailyStrategyHistoryCommandActor)];
 public Type[] ImplementationTypes=>(Type[])family.Clone();public Type[] ActorTypes=>family.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
 public void RequireExact(IActorRegistry actual){if(!ReferenceEquals(actual,this)||!actual.ActorTypes.SequenceEqual(ActorTypes))throw new InvalidOperationException("SOURCE_ROOT.EXACT_HISTORY_IMPORT_ACTOR_FAMILY_REQUIRED");}
}
