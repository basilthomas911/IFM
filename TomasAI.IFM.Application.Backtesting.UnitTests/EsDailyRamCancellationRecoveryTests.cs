using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
/// <summary>Pure cancellation-recovery discharge checks, not live broker/accounting execution.</summary>
public sealed class EsDailyRamCancellationRecoveryTests
{
 sealed record Fixture(EsDailyRamSource Source,Guid Decision,Guid Operation,Guid Grant,BrokerSubmissionRecovery Coverage,BrokerSubmissionOwnership Owner);
 static Fixture Complete()
 {
  var run=Guid.NewGuid();var decision=Guid.NewGuid();var operation=Guid.NewGuid();var grant=Guid.NewGuid();var at=new DateTime(2026,12,4,15,0,0,DateTimeKind.Utc);
  var source=new EsDailyRamSource(new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),new(run,new(2026,12,4),"ES20261218","prepared-test")),8);
  source.ArmOpening(decision);source.BindBrokerOperation(decision,operation);
  var request=new BrokerOrderRequest("test",BrokerEnvironment.Emulator,"order/1",operation,Guid.NewGuid(),BrokerOrderShape.FuturesOutright,false,[],0,0,0,.25m,at,"fixture","fixture",50000,1750);
  var identity=new BrokerSubmissionIdentity(operation,1,"test",decision,"test",1,1,1,11,grant,1);
  var account=new BrokerAccountSnapshot("test","USD",100000,100000,true,true,1,at,[]);
  var coverage=new BrokerSubmissionRecovery("test",2,1,3,2,account,[new(request,identity,2,0,false,true)],[],[],[]);
  var owner=new BrokerSubmissionOwnership("test",2,1,3,true,at);
  return new(source,decision,operation,grant,coverage,owner);
 }
 static bool Release(Fixture f,bool ready=true)=>f.Source.TryReleaseCancelledOpening(f.Decision,f.Operation,1,f.Grant,f.Coverage,f.Owner,ready);
 [Fact] public void ActualCancelledUnfilledRecoveryUnderFreshReadyFenceAllowsNextOpening()
 {
  var f=Complete();Assert.True(Release(f));Assert.Equal(0,f.Source.OpeningCount);
  var next=Guid.NewGuid();f.Source.ArmOpening(next);Assert.Equal(next,f.Source.GetOpeningState(next).OperationId);
 }
 [Theory]
 [InlineData("unknown")][InlineData("old-fence")][InlineData("not-ready")][InlineData("missing-history")][InlineData("late-fill")][InlineData("unconfirmed-cancel")][InlineData("partial-fill")]
 public void FlatSnapshotOrUncertainRecoveryCannotReleaseOriginalPin(string failure)
 {
  var f=Complete();var c=f.Coverage;
  c=failure switch
  {
   "unknown"=>c with{Receipts=[new(BrokerDispatchOutcome.OutcomeUnknown,f.Operation,"order/1","Unknown","fixture",f.Owner.ObservedAtUtc)]},
   "missing-history"=>c with{Orders=[]},
   "late-fill"=>c with{Observations=[new(){Kind=BrokerObservationKind.Execution,ObservationId=Guid.NewGuid(),AccountAlias="test",BrokerOrderId="order/1",OperationId=f.Operation,ContractId="ES20261218",SignedQuantity=1}]},
   "unconfirmed-cancel"=>c with{Orders=[c.Orders[0] with{Cancelled=false}]},
   "partial-fill"=>c with{Orders=[c.Orders[0] with{FilledUnits=1}]},
   _=>c
  };
  f=f with{Coverage=c,Owner=failure=="old-fence"?f.Owner with{OwnerEpoch=1}:f.Owner};
  Assert.False(Release(f,failure!="not-ready"));Assert.Equal(1,f.Source.OpeningCount);
 }
 [Theory][InlineData("cut")][InlineData("pending")][InlineData("bound")]
 public void AlreadyObservedExecutionCannotBeDiscardedByCancelledRecovery(string state)
 {
  var f=Complete();var execution=Guid.NewGuid();
  if(state=="pending")f.Source.RecordPendingExecutionCut(f.Decision,execution,0,50);
  else
  {
   f.Source.Publish(new(f.Source.Identity,1,new(f.Source.Identity.SourceEpoch,"ES20261218",new(2026,12,4),1,100,100,1),100));
   f.Source.RecordExecutionCut(f.Decision,execution,1,100,2);
   if(state=="bound")f.Source.BindFill(f.Decision,execution,1,100,2);
  }
  Assert.False(Release(f));Assert.Equal(1,f.Source.OpeningCount);
 }
}
