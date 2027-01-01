using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
public sealed class EsDailyRamPositionClosureTests
{
 static (BrokerSubmissionRecovery Coverage,Guid Grant,Guid Opening) Complete()
 {
  var grant=Guid.NewGuid();var opening=Guid.NewGuid();var at=new DateTime(2026,12,4,15,0,0,DateTimeKind.Utc);
  BrokerRecoveredSubmission Order(Guid operation,bool closing,int orderId)=>new(
   new("test",BrokerEnvironment.Emulator,"order/"+orderId,operation,Guid.NewGuid(),BrokerOrderShape.FuturesOutright,closing,[],0,0,0,.25m,at.AddHours(1),"fixture","fixture",50000,1750),
   new(operation,1,"test",Guid.NewGuid(),"test",1,1,orderId,11,grant,1),1,1,true,false);
  var account=new BrokerAccountSnapshot("test","USD",100000,100000,true,true,1,at,[]);
  return(new("test",1,1,3,2,account,[Order(opening,false,1),Order(Guid.NewGuid(),true,2)],[],[],[]),grant,opening);
 }
 [Fact] public void ClosedPositionCanReleasePinWithoutRetiringStandingSource()
 {
  var (coverage,grant,opening)=Complete();Assert.True(EsDailyRamPositionClosure.CanRelease(coverage,grant,opening,true));
  var run=Guid.NewGuid();var source=new EsDailyRamSource(new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),new(run,new(2026,12,4),"ES20261218","prepared-test")),8);
  var decision=Guid.NewGuid();source.ArmOpening(decision);source.ReleaseAfterFinancialClosure(decision);
  var next=Guid.NewGuid();source.ArmOpening(next);Assert.Equal(1,source.OpeningCount);Assert.Equal(next,source.GetOpeningState(next).OperationId);
 }
 [Theory]
 [InlineData("incomplete")][InlineData("open-position")][InlineData("pending-order")][InlineData("unknown")][InlineData("missing-close")][InlineData("wrong-trade")][InlineData("unjoined")]
 public void FlatAloneOrUnsettledCoverageCannotReleaseOwnedProtection(string failure)
 {
  var (c,grant,opening)=Complete();
  c=failure switch
  {
   "incomplete"=>c with{Account=c.Account with{Complete=false}},
   "open-position"=>c with{Account=c.Account with{Positions=[new("ES20261218",1,100)]}},
   "pending-order"=>c with{Orders=[c.Orders[0],c.Orders[1] with{Filled=false}]},
   "unknown"=>c with{Receipts=[new(BrokerDispatchOutcome.OutcomeUnknown,Guid.NewGuid(),"order/2","Unknown","fixture",c.Account.AsOfUtc)]},
   "missing-close"=>c with{Orders=[c.Orders[0]]},
   "wrong-trade"=>c with{Orders=[c.Orders[0],c.Orders[1] with{Identity=c.Orders[1].Identity! with{TradeId=12}}]},
   _=>c
  };
  Assert.False(EsDailyRamPositionClosure.CanRelease(c,grant,opening,failure!="unjoined"));
 }
}
