using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

public sealed class SelectedRamActorPopulationTests
{
 [Fact]
 public void Prepared_RAM_population_preserves_financial_owners_and_excludes_legacy_signal_workflow_actors()
 {
  var roster=new BacktestingRamFinancialActorRegistry();var types=roster.ImplementationTypes;
  Assert.Equal(36,types.Length);Assert.Equal(types.Length,types.Distinct().Count());
  Assert.DoesNotContain(types,t=>t.Name.Contains("Realtime",StringComparison.Ordinal)||t.Name=="ApplicationEventActor"||t.Name=="EsDailyTradeExecutionCommandActor");
  Assert.Contains(typeof(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommandActor),types);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor.GeneralLedgerCommandActor),types);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Command.Actor.CapacityReservationCommandActor),types);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Trade.Order.Broker.Event.Actor.BrokerOrderEventActor),types);
  Assert.Contains(typeof(TomasAI.IFM.Domain.BrokerAccount.Event.Actor.BrokerAccountEventActor),types);
  Assert.Equal(types.Select(t=>typeof(IActor<>).MakeGenericType(t)),roster.ActorTypes);
  roster.RequireExact(roster);
 }
}
