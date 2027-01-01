// Existing qualified FinancialRootActorRegistry v4 family, reused for typed RAM source (no fill-ATR actor).
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
/// <summary>Closed existing owning actors. Legacy strategy realtime/opening dispatch and assembly scanning are excluded.
/// Standing-grant command actors require a separate explicit execution profile and are not normal startup actors.
/// The genuine EsDailyPaperOwner issues and retires its grants through the original durable store.</summary>
public sealed class BacktestingRamFinancialActorRegistry:IActorRegistry
{
 public const string Version="IFM.RAM.PreparedFinancialActorFamily.v1";
 static readonly Type[] family=[
  typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor.EsDailyStrategySessionCommandActor),
  typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor.EsDailyStrategyHistoryCommandActor),
  typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Query.EsDailyStrategyQueryActor),
  typeof(TomasAI.IFM.Domain.Reference.StrategyCatalog.Command.Actor.StrategyCatalogCommandActor),
  typeof(TomasAI.IFM.Domain.Reference.Query.Actor.ReferenceQueryActor),
  typeof(TomasAI.IFM.Domain.Reference.LookupType.Query.Actor.LookupTypeQueryActor),
  typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor.FuturesContractQueryActor),
  typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Command.Actor.FuturesContractCommandActor),
  typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Command.Actor.ParameterSetCommandActor),typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor.ParameterSetQueryActor),
  typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Preparation.Query.Actor.ParameterPreparationQueryActor),
  typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Actor.ParameterAssignmentCommandActor),typeof(TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Query.Actor.ParameterAssignmentQueryActor),
  typeof(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommandActor),
  typeof(TomasAI.IFM.Domain.Portfolio.Command.Actor.PortfolioCommandActor),typeof(TomasAI.IFM.Domain.Portfolio.Query.Actor.PortfolioQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.Fund.Command.Actor.PortfolioFundCommandActor),typeof(TomasAI.IFM.Domain.Portfolio.Fund.Query.Actor.PortfolioFundQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor.LedgerConfigurationCommandActor),typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor.GeneralLedgerCommandActor),
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Actor.GeneralLedgerQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Command.Actor.CapacityReservationCommandActor),typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Query.Actor.CapacityReservationQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.FinancialPolicy.Command.Actor.PortfolioFinancialPolicyCommandActor),typeof(TomasAI.IFM.Domain.Portfolio.FinancialPolicy.Query.Actor.PortfolioFinancialPolicyQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.FinancialAuthorityPreparation.Function.Actor.FinancialAuthorityPreparationFunctionActor),
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.FinancialBookPreparation.Function.Actor.FinancialBookPreparationFunctionActor),
  typeof(TomasAI.IFM.Domain.Portfolio.ReferencePreparation.Function.Actor.PortfolioReferenceValidationFunctionActor),
  typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Function.Actor.CapacityReservationFunctionActor),typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Function.Actor.CapacityConsumptionFunctionActor),
  typeof(TomasAI.IFM.Domain.Portfolio.OrderComposition.Function.Actor.PortfolioOrderCompositionFunctionActor),typeof(TomasAI.IFM.Domain.Portfolio.OrderComposition.Function.Actor.PortfolioCloseOrderCompositionFunctionActor),
  typeof(TomasAI.IFM.Domain.Trade.Order.Broker.Event.Actor.BrokerOrderEventActor),
  typeof(TomasAI.IFM.Domain.Trade.Order.Broker.Command.Actor.BrokerOrderCommandActor),
  typeof(TomasAI.IFM.Domain.BrokerAccount.Command.Actor.BrokerAccountCommandActor),
  typeof(TomasAI.IFM.Domain.BrokerAccount.Event.Actor.BrokerAccountEventActor)
 ];
 public Type[] ImplementationTypes=>(Type[])family.Clone();
 public Type[] ActorTypes=>family.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
 public void RequireExact(IActorRegistry actual){if(!ReferenceEquals(this,actual)||!actual.ActorTypes.SequenceEqual(ActorTypes))throw new InvalidOperationException("BACKTEST.RAM.EXACT_ACTOR_FAMILY_REQUIRED");}
}