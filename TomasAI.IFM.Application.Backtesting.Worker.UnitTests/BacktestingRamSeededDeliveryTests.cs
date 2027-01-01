using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Pure source protocol, origin binding and protection; no broker, database or financial owner.</summary>
public sealed class BacktestingRamSeededDeliveryTests
{
 const long Seed=190523,FirstNs=1793716200000013745;
 static EsDailyRamSource Source()
 {
  var run=Guid.NewGuid();return new(new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),
   new(run,new(2026,11,3),"ES20261218","prepared-seeded")),4096);
 }
 static EsDailyRamObservation Row(EsDailyRamSource source,long native,decimal price=7580,bool extension=false)
 {
  var sequence=checked(source.LastSequence+1);var ns=FirstNs+(native-Seed-1)*100;
  return new(source.Identity,sequence,new(source.Identity.SourceEpoch,"ES20261218",new(2026,11,3),sequence,ns,price,3,
   extension,extension?1:0){ObservationAvailableNs=ns+2095692,
    TrendExtremeCoverage=EsDailyExitPolicyVersions.CompletePreparedTrendExtremeCoverage,
    TrendExtremeField=extension?new(price,source.Identity.SourceEpoch,native,Guid.NewGuid(),ns,ns+2095692,7,1)
     {AvailabilityBasis=EsDailyExitPolicyVersions.PreparedSourceAvailability}:null},ns+2095692)
   {CalculationSourceOrdinal=native};
 }
 [Fact] public void Seeded_native_ordinals_publish_as_contiguous_bounded_owner_delivery()
 {
  var source=Source();
  for(var i=1;i<=114371;i++)
  {
   var row=Row(source,Seed+i);source.Publish(row);
   Assert.Equal(i,row.Sequence);Assert.Equal(i,row.Frame.Ordinal);Assert.Equal(Seed+i,row.CalculationSourceOrdinal);
   Assert.Equal(FirstNs+(i-1)*100,row.Frame.EventNs);
  }
  Assert.Equal(114371,source.LastSequence);Assert.Equal(4096,source.RetainedCount);Assert.Null(source.Fault);
  Assert.True(source.TryGetCalculation(Seed+114371,FirstNs+114370*100,out var last));Assert.Equal(114371,last!.Sequence);
 }
 [Theory]
 [InlineData("FuturesItiSignalGeneratedCompleteEvent")]
 [InlineData("PriceMilestone")]
 public void Iti_and_milestone_origin_binding_keep_actual_native_coordinate_and_time(string kind)
 {
  var source=Source();var row=Row(source,Seed+1);source.Publish(row);
  var raw=new EsDailyTypedPreparedSourceCoordinate(source.Identity.SourceEpoch,1,Seed+1,row.Frame.EventNs,
   row.Frame.EventNs+1095692,row.AvailableNs,row.Frame.Price,new string('a',64),new string('b',64));
  var trigger=new EsDailySnapshotCaptureTrigger("prepared",source.Identity.RunId.ToString("D"),Guid.NewGuid(),
   source.Identity.SourceEpoch.ToString("D"),Seed+1,row.Frame.EventNs,row.AvailableNs,raw.ReceiveNs,row.AvailableNs,kind);
  var capture=EsDailyTypedNativeOriginBinding.BindPreparedRam(source.Identity.RunId,trigger,raw,
   new(source.Identity.RunId,source.Identity.SourceEpoch,row,row.CalculationSourceOrdinal));
  Assert.Null(capture.FinancialBlockReason);Assert.Same(trigger,capture.Trigger);
  Assert.Equal(Seed+1,capture.Trigger.SourceOrdinal);Assert.Equal(FirstNs,capture.Trigger.EventNs);
  Assert.Equal(kind,capture.Trigger.PublicationKind);Assert.Equal(1,capture.RamOrigin!.Observation.Sequence);
  var wrong=EsDailyTypedNativeOriginBinding.BindPreparedRam(source.Identity.RunId,trigger with{SourceOrdinal=1},raw,capture.RamOrigin);
  Assert.Contains("ActualProducerCoordinateMismatch",wrong.FinancialBlockReason);
 }
 [Fact] public void Late_fill_catchup_latches_one_exit_in_delivery_coordinates_preserving_native_extremes()
 {
  var source=Source();var decision=Guid.NewGuid();var execution=Guid.NewGuid();var signal=Row(source,Seed+1,100);source.Publish(signal);
  source.ArmOpening(decision);source.RecordExecutionCut(decision,execution,1,signal.Frame.EventNs,2);
  var at=DateTime.UnixEpoch.AddTicks(FirstNs/100);
  var facts=new EsDailyFrozenEntryThresholdExitFacts(signal.Frame.EventNs,execution,decision,10,10,Guid.Empty,1,
   signal.Frame.EventNs,Guid.Empty,0,new string('a',64),2,"fixed","gross"){RamSource=new("PreparedHistorical",source.Identity.SourceEpoch,1)};
  var input=new EsDailyFillProtectionInput(decision,EsDailyPolicyIds.Morning,"ES20261218",new(2026,11,3),source.Identity.SourceEpoch,
   1,signal.Sequence,signal.Frame.EventNs,10,10,null,at.AddHours(1),at.AddHours(6),null,true)
   {ExitPolicyVersion=EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050,FrozenEntryThresholdExitFacts=facts};
  var state=EsDailyMonitoring.Start(input,execution,100,signal.Frame.EventNs,2,10,true,at.AddHours(1),1)
   with{SourceAvailabilityBasis=EsDailyExitPolicyVersions.PreparedSourceAvailability};
  foreach(var value in new[]{(110m,true),(108m,false),(120m,true),(110m,false)})
  {
   var row=Row(source,Seed+source.LastSequence+1,value.Item1,value.Item2);source.Publish(row);
   if(row.Frame.TrendExtremeField is{} extreme)Assert.Equal(row.CalculationSourceOrdinal,extreme.SourceOrdinal);
  }
  Assert.False(source.GetOpeningState(decision).FillBound);source.BindFill(decision,execution,1,signal.Frame.EventNs,2);
  var latches=0;var native=new List<long>();
  void Observe(EsDailyRamObservation row){native.Add(row.CalculationSourceOrdinal);if(state.ExitReason is not null)return;
   state=EsDailyMonitoring.ObserveOwned(state,row.Frame);if(state.ExitReason is not null)latches++;}
  source.Consume(decision,Observe);source.Consume(decision,Observe);
  Assert.Equal(new[]{Seed+2,Seed+3,Seed+4,Seed+5},native);Assert.Equal(1,latches);
  Assert.Equal(5,state.ExitOrdinal);Assert.Equal("PLAN.ES_DAILY.EXPONENTIAL_ENTRY_THRESHOLD",state.ExitReason);
  Assert.Equal(111.5m,state.Stop);Assert.Equal(5,source.GetOpeningState(decision).LastConsumedSequence);
 }
}
