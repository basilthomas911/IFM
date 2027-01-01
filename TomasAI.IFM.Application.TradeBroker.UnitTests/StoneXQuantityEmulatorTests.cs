using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using Xunit;
namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class StoneXQuantityEmulatorTests
{
 const string Account="STONEX-UNIT";const string Contract="ES20270319";
 static readonly DateTime Now=new(2026,12,27,15,0,0,DateTimeKind.Utc);
 sealed class Clock:IBacktestingEmulatorClock{public DateTime UtcNow{get;set;}=Now;public Guid RunId{get;}=Guid.NewGuid();public long RunGeneration=>1;public string IsolationScope=>$"backtesting/{RunId:N}/1";}
 [Theory][InlineData(1)][InlineData(-1)]
 public async Task ActualPaperFillsFifteenReduceOneKeepBasisThenCloseFourteenAndReenter(int direction)
 {
  var clock=new Clock();using var store=new FileEmulatorLedgerStore(Path.Combine(Environment.GetEnvironmentVariable("IFM_STONEX_TEST_ROOT")??Path.Combine(Path.GetTempPath(),"ifm-stonex-quantity"),Guid.NewGuid().ToString("N"),"ledger.json"));var scenario=EmulatorScenario.StoneXPaper(Account,250000m,clock.IsolationScope);
  var ledger=new EmulatorLedger(scenario,clock,store);var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger));
  var grant=new EsDailyExecutionGrant{GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),CommittedEventId=1,GrantRevision=1,PortfolioId=1,FundId=1,AccountAlias=Account,Lane=$"Emulator/{Account}/ES/Daily",ExactContract=Contract,PolicyHash=new string('b',64),CapitalPolicy=new(),Envelope=new(){GrossContracts=15,PositionSlots=1},MaximumConsumedIntents=100};
  var owner=await broker.CaptureSubmissionRecoveryAsync(new(Account,0,0,1000));
  async Task<BrokerOrderRequest> Submit(int id,int qty,bool close,int trade=1)
  {
   var r=new BrokerOrderRequest(Account,BrokerEnvironment.Emulator,$"ESD/1/1/{id}/{trade}",Guid.NewGuid(),Guid.NewGuid(),BrokerOrderShape.FuturesOutright,close,
    [new(Guid.NewGuid(),Contract,qty,null,null,null,50)],Math.Sign(qty)*6000,Math.Sign(qty)*6000,Math.Sign(qty)*6000,.25m,Now.AddHours(1),new string('a',64),new string('b',64),close?0:16529.38m*Math.Abs(qty),close?0:1750m*Math.Abs(qty),BrokerOrderType.Market);
   var identity=new BrokerSubmissionIdentity(r.OperationId,owner.OwnerEpoch,grant.Lane,r.ComponentId,id.ToString(),1,1,id,trade,grant.GrantId,1);
   Assert.True((await broker.SubmitAcknowledgedAsync(r,identity)).AcceptedForProcessing);return r;
  }
  long seq=0;
  async Task Quote(decimal price,int size=100){clock.UtcNow=clock.UtcNow.AddMilliseconds(1);await broker.PublishMarketQuoteAsync(new(Contract,price,price,size,size,clock.UtcNow,1,++seq,clock.IsolationScope+"/Databento/ES"));}
  var opening=await Submit(1,15*direction,false);
  await Quote(6000,1);Assert.Empty((await broker.GetAccountSnapshotAsync()).Positions); // Atomic emulator scope, no fabricated partial fill.
  await Quote(6000);var account=await broker.GetAccountSnapshotAsync();Assert.Equal(15*direction,Assert.Single(account.Positions).SignedQuantity);
  Assert.Equal(250000m-15*2.19m,account.CashBalance);
  var entry=Assert.Single(account.Positions).AveragePrice;Assert.Equal(6000m+direction*.25m,entry);
  var reduction=await Submit(2,-direction,true);await Quote(6000m+direction*10m);
  account=await broker.GetAccountSnapshotAsync();Assert.Equal(14*direction,Assert.Single(account.Positions).SignedQuantity);Assert.Equal(entry,Assert.Single(account.Positions).AveragePrice);
  var restored=new EmulatorLedger(scenario,clock,store).Snapshot();
  Assert.Equal(account.CashBalance,restored.CashBalance);Assert.Equal(14*direction,Assert.Single(restored.Positions).SignedQuantity);Assert.Equal(entry,Assert.Single(restored.Positions).AveragePrice);
  var cut=await broker.ReadSubmissionCoverageAsync(owner.OwnerEpoch,1000);var exposure=EsDailyBrokerRecoveryNormalizer.CurrentExposure(grant,cut,owner.OwnerEpoch);Assert.Equal(14*direction,exposure.SignedPosition);
  Assert.Equal(15,cut.Orders.Single(o=>o.Request.OperationId==opening.OperationId).FilledUnits);Assert.Equal(1,cut.Orders.Single(o=>o.Request.OperationId==reduction.OperationId).FilledUnits);
  await Submit(3,-14*direction,true);await Quote(6000m+direction*20m);
  account=await broker.GetAccountSnapshotAsync();Assert.Empty(account.Positions);Assert.Equal(264059.30m,account.CashBalance);
  cut=await broker.ReadSubmissionCoverageAsync(owner.OwnerEpoch,1000);Assert.Equal(0,EsDailyBrokerRecoveryNormalizer.CurrentExposure(grant,cut,owner.OwnerEpoch).SignedPosition);
  Assert.Equal(EmulatorScenario.StoneXPolicyVersion,store.Load()!.CapitalPolicyVersion);
  _ =new EmulatorLedger(scenario,clock,store);
  await Submit(4,direction,false,2);await Quote(6000);Assert.Equal(direction,Assert.Single((await broker.GetAccountSnapshotAsync()).Positions).SignedQuantity);
 }
 [Fact] public async Task CapPendingOpenAndOvercloseAreRejectedBeforeExecution()
 {
  var clock=new Clock();var ledger=new EmulatorLedger(EmulatorScenario.StoneXPaper(Account,250000,clock.IsolationScope),clock);
  var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger));
  BrokerOrderRequest R(string id,int q,bool closing=false)=>new(Account,BrokerEnvironment.Emulator,id,Guid.NewGuid(),Guid.NewGuid(),BrokerOrderShape.FuturesOutright,closing,[new(Guid.NewGuid(),Contract,q,null,null,null,50)],6001,6001,6001,.25m,Now.AddMinutes(1),"approval","contract",100,100,BrokerOrderType.Market);
  Assert.Equal(BrokerDispatchOutcome.RejectedLocally,(await broker.PlaceAsync(R("sixteen",16))).Outcome);
  Assert.Equal(BrokerDispatchOutcome.AcceptedForDispatch,(await broker.PlaceAsync(R("fifteen",15))).Outcome);
  Assert.Equal(BrokerDispatchOutcome.RejectedLocally,(await broker.PlaceAsync(R("overlap",1))).Outcome);
  await broker.PublishMarketQuoteAsync(new(Contract,6000,6000,100,100,Now,1,1,clock.IsolationScope+"/Databento/ES"));
  Assert.Equal(BrokerDispatchOutcome.RejectedLocally,(await broker.PlaceAsync(R("add-back",1))).Outcome);
  Assert.Equal(BrokerDispatchOutcome.RejectedLocally,(await broker.PlaceAsync(R("reverse",-16,true))).Outcome);
  Assert.Equal(BrokerDispatchOutcome.AcceptedForDispatch,(await broker.PlaceAsync(R("reduce",-1,true))).Outcome);
  Assert.Equal(BrokerDispatchOutcome.RejectedLocally,(await broker.PlaceAsync(R("second-close",-14,true))).Outcome);
 }
 [Fact] public void ProfileCannotReinterpretAnExistingLegacyLedger()
 {
  var clock=new Clock();var store=new InMemoryEmulatorLedgerStore();store.Save(new(1000000m,0,1,[],[],[],[],[],IsolationScope:clock.IsolationScope,AccountAlias:Account));
  Assert.Throws<InvalidDataException>(()=>new EmulatorLedger(EmulatorScenario.StoneXPaper(Account,250000,clock.IsolationScope),clock,store));
 }
}
