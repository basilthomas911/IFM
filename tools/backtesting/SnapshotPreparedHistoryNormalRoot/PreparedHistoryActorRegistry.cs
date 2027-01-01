using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
/// <summary>Only genuine normal reference/history/deployment metadata actors. No financial or live-feed owner.</summary>
public sealed class PreparedHistoryActorRegistry:IActorRegistry
{
 static readonly Type[] family=[
 typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor.EsDailyStrategySessionCommandActor),
 typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor.EsDailyStrategyHistoryCommandActor),
 typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Query.EsDailyStrategyQueryActor),
 typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Command.Actor.ParameterSetCommandActor),
 typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor.ParameterSetQueryActor),
 typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Preparation.Query.Actor.ParameterPreparationQueryActor),
 typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Actor.ParameterAssignmentCommandActor),
 typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Query.Actor.ParameterAssignmentQueryActor),
 typeof(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommandActor),
 typeof(TomasAI.IFM.Domain.Reference.StrategyCatalog.Command.Actor.StrategyCatalogCommandActor),
 typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor.FuturesContractQueryActor)];
 public Type[] ImplementationTypes=>(Type[])family.Clone();public Type[] ActorTypes=>family.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
 public void RequireExact(IActorRegistry actual){if(!ReferenceEquals(actual,this)||!actual.ActorTypes.SequenceEqual(ActorTypes))throw new InvalidOperationException("PREPARED.ROOT.EXACT_METADATA_ACTORS_REQUIRED");}
}
