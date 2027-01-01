using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class BacktestingPreparedRamExecutionTrackerTests
{
 sealed class Fixture
 {
  public readonly Guid Decision=Guid.NewGuid(),Intent=Guid.NewGuid(),Execution=Guid.NewGuid();
  public readonly EsDailyRamSource Source;public readonly ReplayTimeProvider Clock;
  public readonly BacktestingPreparedRamExecutionTracker Tracker;public int Changes;
  public long Ns=>checked((Clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  public Fixture()
  {
   var run=Guid.NewGuid();Clock=new(new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero),new(run,1));
   Source=new(new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),new(run,new(2026,11,4),"ES20261218","PreparedHistorical.v1")),8);
   Publish(1,Ns-200);Source.ArmOpening(Decision);Source.BindBrokerOperation(Decision,Intent);
   Tracker=new(Source,Clock,8,()=>Changes++);Tracker.RecordQuote(10,1);
  }
  public void Publish(long sequence,long ns)=>Source.Publish(new(Source.Identity,sequence,new(Source.Identity.SourceEpoch,
   Source.Identity.Session.Contract,Source.Identity.Session.Date,sequence,ns,6000,1),ns));
  public FrameworkBrokerObservation Fact()=>new(){Kind=FrameworkObservationKind.Execution,ObservationId=Execution,
   AccountAlias="IsolatedPaper",BrokerOrderId="order",OperationId=Intent,ContractId=Source.Identity.Session.Contract,
   SourceEpoch=1,SourceSequence=10,OccurredAtUtc=Clock.GetUtcNow().UtcDateTime,SignedQuantity=1,Price=6000};
 }
 [Fact]
 public void CapturesBeforePersistenceAndPublishesOnlyAfterRealCommitConfirmation()
 {
  var f=new Fixture();var commit=f.Tracker.Prepare([f.Fact()],1,1)!;
  Assert.False(f.Source.TryGetExecutionCut(f.Execution,out _));Assert.Equal(0,f.Changes);
  f.Publish(2,f.Ns+100);commit.ConfirmCommitted();
  Assert.True(f.Source.TryGetExecutionCut(f.Execution,out var cut));
  Assert.Equal(1,cut!.ExecutionSequence);Assert.Equal(2,cut.FirstEligibleSequence);Assert.Equal(1,f.Changes);
  commit.ConfirmCommitted();Assert.Equal(1,f.Changes);
 }
 [Fact]
 public void RollbackDoesNotCreateAnExecutionCutOrWakeFinancialOwner()
 {
  var f=new Fixture();var commit=f.Tracker.Prepare([f.Fact()],1,1)!;commit.ConfirmNotCommitted();
  Assert.False(f.Source.TryGetExecutionCut(f.Execution,out _));Assert.False(f.Source.IsPendingExecution(f.Execution));
  Assert.Equal(0,f.Changes);Assert.Throws<InvalidOperationException>(()=>commit.ConfirmCommitted());
 }
 [Fact]
 public void ResolvesRoundedClockCutOnlyWhenAnActuallyEligibleObservationArrives()
 {
  var f=new Fixture();f.Tracker.Prepare([f.Fact()],1,1)!.ConfirmCommitted();
  Assert.True(f.Source.IsPendingExecution(f.Execution));
  f.Publish(2,f.Ns-50);f.Tracker.SourceAdvanced();Assert.True(f.Source.IsPendingExecution(f.Execution));
  Assert.Equal(1,f.Changes);
  f.Publish(3,f.Ns+25);f.Tracker.SourceAdvanced();Assert.True(f.Source.TryGetExecutionCut(f.Execution,out var cut));
  Assert.Equal(3,cut!.FirstEligibleSequence);Assert.Equal(2,f.Changes);
  f.Tracker.SourceAdvanced();Assert.Equal(2,f.Changes);
 }
 [Fact]
 public void AnOlderExecutableQuoteAuthenticatesLiquidityWithoutBackdatingTheExecutionCut()
 {
  var f=new Fixture();f.Publish(2,f.Ns-50);
  var commit=f.Tracker.Prepare([f.Fact()],1,1)!;
  f.Publish(3,f.Ns+100);commit.ConfirmCommitted();
  Assert.True(f.Source.TryGetExecutionCut(f.Execution,out var cut));
  Assert.Equal(2,cut!.ExecutionSequence);Assert.Equal(3,cut.FirstEligibleSequence);
 }
 [Fact]
 public void AnUnknownQuoteCannotBeNormalizedIntoAnExecutionSourceCut()
 {
  var f=new Fixture();var fact=f.Fact() with{SourceSequence=99};
  Assert.Throws<InvalidDataException>(()=>f.Tracker.Prepare([fact],1,1));
  Assert.False(f.Source.TryGetExecutionCut(f.Execution,out _));Assert.Equal(0,f.Changes);
 }
}
