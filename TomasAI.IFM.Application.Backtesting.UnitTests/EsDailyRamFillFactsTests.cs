using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
public sealed class EsDailyRamFillFactsTests
{
 static BrokerObservation Fact(BrokerObservationKind kind,string order="order/1")=>new(){Kind=kind,ObservationId=Guid.NewGuid(),AccountAlias="test",BrokerOrderId=order,Commission=kind==BrokerObservationKind.Commission?1m:0m};
 [Fact] public void ExecutionOnlyRemainsPendingAndLaterActualFeeMakesTheSameFillReady()
 {
  var execution=Fact(BrokerObservationKind.Execution);
  Assert.False(EsDailyRamFillFacts.TryRead([execution],"order/1",out var pending));Assert.Null(pending);
  var fee=Fact(BrokerObservationKind.Commission);
  Assert.True(EsDailyRamFillFacts.TryRead([execution,fee],"order/1",out var ready));
  Assert.Same(execution,ready!.Execution);Assert.Same(fee,ready.Commission);
 }
 [Fact] public void FeeOnlyRemainsPendingUntilActualExecutionExists()
 {Assert.False(EsDailyRamFillFacts.TryRead([Fact(BrokerObservationKind.Commission)],"order/1",out var pending));Assert.Null(pending);}
 [Fact] public void AnotherOrdersFeeCannotCompleteTheOpeningFacts()
 {Assert.False(EsDailyRamFillFacts.TryRead([Fact(BrokerObservationKind.Execution),Fact(BrokerObservationKind.Commission,"order/2")],"order/1",out _));}
 [Theory][InlineData(BrokerObservationKind.Execution)][InlineData(BrokerObservationKind.Commission)]
 public void ConflictingMultipleFactsStillFailTheUniqueFinancialFactContract(BrokerObservationKind duplicate)
 {
  var observations=new[]{Fact(BrokerObservationKind.Execution),Fact(BrokerObservationKind.Commission),Fact(duplicate)};
  Assert.Throws<InvalidOperationException>(()=>EsDailyRamFillFacts.TryRead(observations,"order/1",out _));
 }
}
