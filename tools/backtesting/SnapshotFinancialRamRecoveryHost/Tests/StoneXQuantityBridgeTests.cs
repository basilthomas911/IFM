using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Application.TradeBroker.Contracts;

public sealed class StoneXQuantityBridgeTests
{
 static readonly DateTime Now=new(2026,12,27,15,0,0,DateTimeKind.Utc);
 sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>new(Now);}
 static EsDailyExecutionGrant Grant()=>new(){GrantId=Guid.NewGuid(),OwnerGeneration=Guid.NewGuid(),AccountAlias="STONEX",Lane="Emulator/STONEX/ES/Daily",PortfolioId=1,FundId=1,GrantRevision=1,CommittedEventId=1,ExactContract="ES20270319",PolicyHash=new string('a',64),ValidUntilUtc=Now.AddHours(1),CapitalPolicy=new(),Envelope=new(){GrossContracts=15,PositionSlots=1},AvailableCash=250000m};
 [Theory][InlineData(15,-1)][InlineData(-15,1)]
 public void ProducerPreparesDistinctMatchedReductionAndRemainingFullCloseEvenAfterGrantExpiry(int opened,int close)
 {
  var grant=Grant() with{ValidUntilUtc=Now.AddSeconds(-1)};var permit=new EsDailyExecutionHostPermit();var producer=new EsDailyExecutionCommandProducer(permit,new Clock());var position=Guid.NewGuid();
  EsDailyExposureEvidence Cut(int q,long revision)=>new(){SignedPosition=q,Contract=grant.ExactContract,PositionGeneration=position,TradeId=1,ObservedAtUtc=Now,BrokerOwnerEpoch=1,SnapshotRevision=revision,CoverageComplete=true,ConfirmedCash=250000};
  producer.Publish(grant,Cut(opened,1),permit);var decision=Guid.NewGuid();
  Assert.True(producer.TryCreateReduction(decision,EsDailyExecutionPolicy.MorningBear,1,6000,1,out var reduction));Assert.Equal(close,reduction!.Proposal!.SignedQuantity);
  Assert.False(producer.TryCreateReduction(decision,EsDailyExecutionPolicy.MorningBear,1,6000,16,out _));
  producer.Publish(grant,Cut(opened+close,2),permit);
  Assert.True(producer.TryCreateClosing(decision,EsDailyExecutionPolicy.MorningBear,2,6000,out var final));Assert.Equal(-(opened+close),final!.Proposal!.SignedQuantity);Assert.NotEqual(reduction.Proposal.ConsumptionKey,final.Proposal.ConsumptionKey);
 }
 [Theory][InlineData(15)][InlineData(-15)]
 public void AuthorizedBrokerPriceRemainsPerContractWhileCapitalAndLossAreWholePosition(int signed)
 {
  var grant=Grant();var p=new EsDailyExecutionProposal{IntentId=Guid.NewGuid(),DecisionId=Guid.NewGuid(),RootSymbol="ES",Horizon="Daily",Contract=grant.ExactContract,SignedQuantity=signed,LimitPrice=6000,Requirements=new(){MarginFunding=247500,FeeReserve=440.70m,LossCharge=26250}};
  var h=new EsDailyExecutionHold(p.IntentId,"key","hash",1,1,false,signed,EsDailySubmissionDisposition.Accepted,p.DecisionId);
  var r=CachedAuthorizedBrokerRequestFactory.Create(grant,p,h);Assert.Equal(Math.Sign(signed)*6000,r.SignedNetDebitLimit);Assert.Equal(signed,r.Legs.Single().SignedQuantity);Assert.Equal(247940.70m,r.RequiredCapital);Assert.Equal(26250,r.MaximumLoss);
 }
 [Fact] public void StoneXMatchedCloseUsesUrgentMarketWithoutOpeningCapital()
 {
  var grant=Grant();var p=new EsDailyExecutionProposal{IntentId=Guid.NewGuid(),DecisionId=Guid.NewGuid(),RootSymbol="ES",Horizon="Daily",Contract=grant.ExactContract,SignedQuantity=-14,LimitPrice=6000};
  var h=new EsDailyExecutionHold(p.IntentId,"close","hash",2,1,true,-14,EsDailySubmissionDisposition.Accepted,p.DecisionId);
  var r=CachedAuthorizedBrokerRequestFactory.Create(grant,p,h);Assert.Equal(BrokerOrderType.Market,r.OrderType);Assert.Equal("Urgent",r.AlgorithmPace);Assert.Equal(0,r.RequiredCapital);Assert.Equal(0,r.MaximumLoss);
 }
 [Fact] public async Task StoneXAccountingCannotSilentlyFallBackToPrincipalCash()
 {
  var grant=Grant();var account=new BrokerAccountSnapshot(grant.AccountAlias,"USD",250000,250000,true,true,1,Now,[]);
  var cut=new BrokerSubmissionRecovery(grant.AccountAlias,1,1,1,1,account,[],[],[],[]);
  var accounting=new EsDailyFillAccounting(null!,null!,new Clock(),new TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model.FuturesCashAccountingPolicy("LegacyPrincipal.v1"));
  var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>accounting.ReconcileAsync(grant,cut,default));Assert.Contains("principal accounting is forbidden",error.Message);
 }
 [Theory]
 [InlineData("BusyDropped","BusyDropped",false,true)][InlineData("Rejected","NotReady",false,true)]
 [InlineData("Rejected","MatchedPositionRequired",false,true)][InlineData("Unresolved","Unknown",false,false)]
 [InlineData("Accepted","Accepted",false,false)][InlineData("Refused","RejectedLocally",false,false)]
 [InlineData("Rejected","InvalidCommand",false,false)][InlineData("BusyDropped","BusyDropped",true,false)]
 public void OnlyExplicitUncommittedExitPreparationCanRetry(string outcome,string category,bool committed,bool retry)
 {
  Assert.Equal(retry,EsDailyClosePreparationRetry.IsKnownNoEffect(new(Guid.NewGuid(),Guid.Empty,outcome,category,HistoryCommitted:committed)));
 }
 [Fact] public void IdentifiedIntentOrBrokerEffectCannotBeRetriedAsLocalPreparation()
 {
  Assert.False(EsDailyClosePreparationRetry.IsKnownNoEffect(new(Guid.NewGuid(),Guid.NewGuid(),"BusyDropped","BusyDropped")));
  Assert.False(EsDailyClosePreparationRetry.IsKnownNoEffect(new(Guid.NewGuid(),Guid.Empty,"BusyDropped","BusyDropped","broker-order")));
 }
 [Fact] public void LegacyGrantCannotPrepareMultiContractClose()
 {
  var grant=Grant() with{CapitalPolicy=null,Envelope=new(){GrossContracts=1,PositionSlots=1}};var permit=new EsDailyExecutionHostPermit();var p=new EsDailyExecutionCommandProducer(permit,new Clock());
  p.Publish(grant,new(){SignedPosition=15,TradeId=1,PositionGeneration=Guid.NewGuid(),Contract=grant.ExactContract,ObservedAtUtc=Now,BrokerOwnerEpoch=1,SnapshotRevision=1,CoverageComplete=true},permit);
  Assert.False(p.TryCreateClosing(Guid.NewGuid(),EsDailyExecutionPolicy.MorningBull,1,6000,out _));
 }
}
