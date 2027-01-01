using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Pure RAM tests; no database, account, broker or financial execution.</summary>
public sealed class EsDailyRamSourceTests
{
 static EsDailyRamSource New(int capacity=8){var run=Guid.NewGuid();return new(new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),new(run,new DateOnly(2026,12,4),"ES20261218","controlled-ram")),capacity);}
 static EsDailyRamObservation Row(EsDailyRamSource s,long sequence,decimal price=100m,long? ns=null)=>new(s.Identity,sequence,new(s.Identity.SourceEpoch,s.Identity.Session.Contract,s.Identity.Session.Date,sequence,ns??sequence*100,price,1),ns??sequence*100);
 static Guid Bind(EsDailyRamSource s,long cut=1,long first=2){var id=Guid.NewGuid();s.ArmOpening(id);var execution=Guid.NewGuid();s.RecordExecutionCut(id,execution,cut,cut==0?50:cut*100,first);s.BindFill(id,execution,cut,cut==0?50:cut*100,first);return id;}

 [Fact] public void DelayedFillAndFeeRetainPricePathBeforeNotification(){
  var s=New();s.Publish(Row(s,1));var id=Guid.NewGuid();var execution=Guid.NewGuid();s.ArmOpening(id);s.RecordExecutionCut(id,execution,1,100,2);
  s.Publish(Row(s,2,110));s.Publish(Row(s,3,95));Assert.False(s.GetOpeningState(id).FillBound);
  s.BindFill(id,execution,1,100,2);var seen=new List<(long,decimal)>();s.Consume(id,x=>seen.Add((x.Sequence,x.Frame.Price)));
  Assert.Equal(new[]{(2L,110m),(3L,95m)},seen);Assert.Equal(3,s.GetOpeningState(id).LastConsumedSequence);
 }
 [Fact] public void HandoverAndDuplicateFillUseOneCursor(){
  var s=New();s.Publish(Row(s,1));var id=Bind(s);var cut=s.GetOpeningState(id).ExecutionCut!;
  s.Publish(Row(s,2));var seen=new List<long>();s.Consume(id,x=>seen.Add(x.Sequence));
  s.BindFill(id,cut.ExecutionId,1,100,2);s.Publish(Row(s,3));s.Consume(id,x=>seen.Add(x.Sequence));s.Consume(id,x=>seen.Add(x.Sequence));Assert.Equal(new[]{2L,3L},seen);
 }
 [Fact] public void PreFirstObservationExecutionHasExplicitZeroCut(){
  var s=New();var id=Bind(s,0,1);s.Publish(Row(s,1));var seen=new List<long>();s.Consume(id,x=>seen.Add(x.Sequence));Assert.Equal(new[]{1L},seen);
 }
 [Fact] public void TiedTimestampsKeepExplicitOrdinalOrder(){
  var s=New();s.Publish(Row(s,1,100,100));var id=Guid.NewGuid();var execution=Guid.NewGuid();s.ArmOpening(id);s.RecordExecutionCut(id,execution,1,100,1);s.BindFill(id,execution,1,100,1);
  s.Publish(Row(s,2,101,100));var seen=new List<long>();s.Consume(id,x=>seen.Add(x.Sequence));Assert.Equal(new[]{1L,2L},seen);
 }
 [Fact] public void PendingFillOverflowRetainsAndFencesOwner(){
  var s=New(2);s.Publish(Row(s,1));var id=Guid.NewGuid();s.ArmOpening(id);s.Publish(Row(s,2));Assert.Throws<InvalidDataException>(()=>s.Publish(Row(s,3)));
  Assert.Equal("ES_DAILY.RAM_SOURCE.RETENTION_OVERFLOW",s.Fault);Assert.Equal(2,s.LastSequence);Assert.False(s.GetOpeningState(id).FillBound);Assert.Throws<InvalidDataException>(()=>s.ArmOpening(Guid.NewGuid()));
 }
 [Fact] public void ConsumedRowsPermitBoundedRingReuse(){
  var s=New(2);s.Publish(Row(s,1));var id=Bind(s);var seen=new List<long>();for(var i=2;i<=100;i++){s.Publish(Row(s,i));s.Consume(id,x=>seen.Add(x.Sequence));}
  Assert.Equal(99,seen.Count);Assert.Equal(2,s.RetainedCount);Assert.Null(s.Fault);
 }
 [Fact] public void ActualExecutionMappingIsRequired(){
  var s=New();s.Publish(Row(s,1));var id=Guid.NewGuid();s.ArmOpening(id);Assert.Throws<InvalidDataException>(()=>s.BindFill(id,Guid.NewGuid(),1,100,2));Assert.Equal("ES_DAILY.RAM_SOURCE.RECORDED_EXECUTION_CUT_REQUIRED",s.Fault);
 }
 [Fact] public void UnknownCutAndSourceGapKeepOwner(){
  var s=New();s.Publish(Row(s,1));var id=Guid.NewGuid();s.ArmOpening(id);Assert.Throws<InvalidDataException>(()=>s.RecordExecutionCut(id,Guid.NewGuid(),2,200,3));Assert.Equal(id,s.GetOpeningState(id).OperationId);
  var gap=New();Assert.Throws<InvalidDataException>(()=>gap.Publish(Row(gap,2)));
 }
 [Fact] public void ConflictingDuplicateFaultsButExactDuplicateIsIdempotent(){
  var s=New();var row=Row(s,1);s.Publish(row);s.Publish(row);Assert.Equal(1,s.LastSequence);Assert.Throws<InvalidDataException>(()=>s.Publish(row with{Frame=row.Frame with{Price=101}}));
 }
 [Fact] public void StrategyCancellationDoesNotCancelFinanciallyOwnedSource(){
  using var strategy=new CancellationTokenSource();var s=New();s.Publish(Row(s,1));var id=Bind(s);strategy.Cancel();s.Publish(Row(s,2));long seen=0;s.Consume(id,x=>seen=x.Sequence);Assert.Equal(2,seen);
 }
 [Fact] public void BrokerIntentRemainsBoundToDecisionOwner(){
  var s=New();var id=Guid.NewGuid();var intent=Guid.NewGuid();s.ArmOpening(id);s.BindBrokerOperation(id,intent);s.BindBrokerOperation(id,intent);Assert.True(s.TryResolveBrokerOperation(intent,out var actual));Assert.Equal(id,actual);Assert.Throws<InvalidDataException>(()=>s.BindBrokerOperation(id,Guid.NewGuid()));
 }
 [Fact] public void CallbackFailureKeepsCursorAndOwner(){
  var s=New();s.Publish(Row(s,1));var id=Bind(s);s.Publish(Row(s,2));Assert.Throws<InvalidOperationException>(()=>s.Consume(id,_=>throw new InvalidOperationException("failed")));Assert.Equal(1,s.GetOpeningState(id).LastConsumedSequence);Assert.NotNull(s.Fault);
 }
 [Fact] public void ObservationAtHandoverBelongsToNextWatermarkExactlyOnce(){
  var s=New();s.Publish(Row(s,1));var id=Bind(s);s.Publish(Row(s,2));s.Publish(Row(s,3));var seen=new List<long>();
  s.Consume(id,x=>{seen.Add(x.Sequence);if(x.Sequence==2)s.Publish(Row(s,4));});
  Assert.Equal(new[]{2L,3L},seen);s.Consume(id,x=>seen.Add(x.Sequence));Assert.Equal(new[]{2L,3L,4L},seen);
 }
 [Fact] public void LogicalClockCeilingResolvesOnlyAfterAnActuallyEligibleObservation(){
  var s=New();s.Publish(Row(s,1,100,100));var id=Guid.NewGuid();var execution=Guid.NewGuid();s.ArmOpening(id);
  s.RecordPendingExecutionCut(id,execution,1,199);s.Publish(Row(s,2,101,120));s.Publish(Row(s,3,102,150));
  Assert.True(s.IsPendingExecution(execution));Assert.False(s.TryGetExecutionCut(execution,out _));
  s.Publish(Row(s,4,103,200));Assert.False(s.IsPendingExecution(execution));Assert.True(s.TryGetExecutionCut(execution,out var cut));
  Assert.Equal(4,cut!.FirstEligibleSequence);s.BindFill(id,execution,1,199,4);var seen=new List<long>();s.Consume(id,x=>seen.Add(x.Sequence));Assert.Equal(new[]{4L},seen);
 }
 [Fact] public void CannotSkipAnEligiblePostFillObservationToUseNewestPrice(){
  var s=New();s.Publish(Row(s,1,100,100));var id=Guid.NewGuid();s.ArmOpening(id);s.Publish(Row(s,2,101,201));s.Publish(Row(s,3,102,202));
  Assert.Throws<InvalidDataException>(()=>s.RecordExecutionCut(id,Guid.NewGuid(),1,200,3));Assert.Equal("ES_DAILY.RAM_SOURCE.SKIPPED_ELIGIBLE_OBSERVATION",s.Fault);
 }
 [Fact] public void CalculationAndDeliveryOrdinalsRemainDistinct(){
  var s=New();s.Publish(Row(s,1) with{CalculationSourceOrdinal=7});Assert.True(s.TryGetCalculation(7,100,out var actual));Assert.Equal(1,actual!.Sequence);Assert.False(s.TryGetCalculation(1,100,out _));
 }
}
