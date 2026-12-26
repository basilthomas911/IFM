using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor;
namespace Ifm.SnapshotNativeJournalRoot;
/// <summary>Exactly one normal source command owner plus its genuine exact-contract query endpoint.
/// No ITI realtime, workflow, historical preparation, broker, order or financial actor is admitted.</summary>
public sealed class NativeJournalActorRegistry:IActorRegistry
{
 static readonly Type[] family=[typeof(EsDailyStrategySessionCommandActor),typeof(FuturesContractQueryActor)];
 public Type[] ImplementationTypes=>(Type[])family.Clone();public Type[] ActorTypes=>family.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
 public void RequireExact(IActorSupervisor actual)
 {if(actual.GetType()!=typeof(TomasAI.IFM.Application.EventModelActor.ActorSupervisor)||!ReferenceEquals(actual.Container.Resolve<IActorRegistry>(),this))throw new InvalidDataException("NATIVE.JOURNAL.EXACT_NORMAL_SOURCE_REGISTRY_REQUIRED");}
}
