using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public static partial class EsDailyMonitoring
{
 static EsDailyMorningBullDualStop StartEntryThresholdDual(EsDailyFillProtectionInput input,Guid executionId,decimal fill,long fillNs)
 {
  var f=input.FrozenEntryThresholdExitFacts??throw new ArgumentException("ES_DAILY.DUAL.ENTRY_THRESHOLD_FACTS_REQUIRED");
  ValidateEntryThresholdFacts(f,fillNs,executionId,input.DecisionId,input.SourceEpoch);
  if(BitConverter.DoubleToInt64Bits(f.LockedThreshold)!=BitConverter.DoubleToInt64Bits(input.Threshold)||f.RoundedDistance!=input.TrailDistance||f.SignalOrdinal!=input.SignalOrdinal||f.SignalNs!=input.SignalNs)
   throw new InvalidDataException("ES_DAILY.DUAL.ENTRY_THRESHOLD_BINDING_CHANGED");
  return new(null,0,fill+decimal.Ceiling(f.RoundTripCostUsd/12.5m)*.25m,false,null,null,null,null)
   {EntryThresholdFacts=f,FrozenEntryThresholdDistance=f.RoundedDistance,ExponentialTightening=input.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050?new(.5m,5m,MinimumExponentialWidth(f.RoundedDistance),null,0,f.RoundedDistance):null};
 }
 static void ValidateEntryThresholdFacts(EsDailyFrozenEntryThresholdExitFacts f,long fillNs,Guid executionId,Guid decisionId,Guid journalEpoch)
 {
  if(f.ActualFillNs!=fillNs||f.FillObservationId!=executionId||f.DecisionId!=decisionId||!ValidEntrySource(f,journalEpoch)||f.SignalOrdinal<=0||f.SignalNs<=0||f.SignalNs>fillNs||!double.IsFinite(f.LockedThreshold)||f.LockedThreshold<=0||f.LockedThreshold>(double)decimal.MaxValue||f.RoundedDistance<=0||f.RoundedDistance!=EsDailyCalculations.ExecutableTrailDistance(f.LockedThreshold)||(f.SnapshotHash is null||f.SnapshotHash.Length!=64)||!f.SnapshotHash.All(char.IsAsciiHexDigitLower)||f.RoundTripCostUsd<0||string.IsNullOrWhiteSpace(f.CostModelId)||string.IsNullOrWhiteSpace(f.CostPriceBasis))
   throw new InvalidDataException("ES_DAILY.DUAL.ENTRY_THRESHOLD_PROVENANCE_INVALID");
 }
 static bool ValidEntrySource(EsDailyFrozenEntryThresholdExitFacts f,Guid sourceEpoch)
  =>f.RamSource is{} ram
   ?f.JournalEpoch==Guid.Empty&&f.NativeEpoch==Guid.Empty&&f.NativeOrdinal==0&&ram.SourceEpoch==sourceEpoch&&ram.SignalOrdinal==f.SignalOrdinal&&ram.SourceKind is "PreparedHistorical" or "LiveNative"
   :f.JournalEpoch==sourceEpoch&&f.NativeEpoch!=Guid.Empty&&f.NativeOrdinal>0;
 static decimal DualDistance(EsDailyPositionMonitoring state)=>EsDailyExitPolicyVersions.IsEntryThresholdDual(state.ExitPolicyVersion)
  ?state.MorningBullDualStop!.FrozenEntryThresholdDistance??throw new InvalidDataException("ES_DAILY.DUAL.ENTRY_THRESHOLD_DISTANCE_REQUIRED")
  :state.MorningBullDualStop!.FrozenAtrDistance;
 static void ValidateEntryThresholdDual(EsDailyPositionMonitoring state)
 {
  if(state.Policy!=EsDailyPolicyIds.Morning||state.MorningBullDualStop is not{} d||state.CashDrawdown is not null||d.FillFacts is not null||d.FrozenAtrDistance!=0||d.EntryThresholdFacts is not{} facts)
   throw new InvalidDataException("ES_DAILY.DUAL.ENTRY_THRESHOLD_BASIS_INVALID");
  ValidateExponentialTightening(state,d,facts.RoundedDistance);
  ValidateEntryThresholdFacts(facts,state.FillNs,state.ExecutionId,state.DecisionId,state.SourceEpoch);
  if(facts.SignalOrdinal>state.LastOrdinal||facts.RoundedDistance!=d.FrozenEntryThresholdDistance||facts.RoundedDistance!=state.TrailDistance||d.CostCoveredFloor!=state.FillPrice+decimal.Ceiling(facts.RoundTripCostUsd/12.5m)*.25m||
   (d.Activated?d.ActivationOrdinal is null||d.ActivationOrdinal>state.LastOrdinal||d.ExtremeAnchor is not{} anchor||anchor<=0||anchor%.25m!=0||d.ActiveStop is not{} stop||stop<d.CostCoveredFloor||stop<anchor-facts.RoundedDistance||stop%.25m!=0||d.LastExtremeField is not{} last||!ValidField(last,state.LastObservationAvailableNs??0,state.SourceAvailabilityBasis)||last.EventNs>state.LastNs||anchor<last.Price
    :d.ActivationOrdinal is not null||d.ExtremeAnchor is not null||d.ActiveStop is not null||d.LastExtremeField is not null))
   throw new InvalidDataException("ES_DAILY.DUAL.ENTRY_THRESHOLD_CHECKPOINT_CHANGED");
 }
 static decimal MinimumExponentialWidth(decimal originalWidth)=>decimal.Ceiling(originalWidth/.5m)*.25m;
 static (int Stage,decimal Width) ExponentialWidth(decimal originalWidth,decimal activationAnchor,decimal highestAnchor)
 {
  var n=decimal.Floor((highestAnchor-activationAnchor)/5m);
  if(n<0||n>int.MaxValue)throw new InvalidDataException("ES_DAILY.EXPONENTIAL.STAGE_INVALID");
  var stage=(int)n;var minimum=MinimumExponentialWidth(originalWidth);var cap=originalWidth-minimum;
  decimal reduction=0,increment=.5m;
  // Saturate at the common minimum without decimal overflow for very large genuine advances.
  for(var i=0;i<stage&&reduction<cap;i++){reduction=Math.Min(cap,reduction+increment);increment=Math.Min(cap,increment*2);}
  return(stage,Math.Max(minimum,originalWidth-reduction));
 }
 static void ValidateExponentialTightening(EsDailyPositionMonitoring state,EsDailyMorningBullDualStop d,decimal originalWidth)
 {
  if(state.ExitPolicyVersion!=EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050){if(d.ExponentialTightening is not null)throw new InvalidDataException("ES_DAILY.EXPONENTIAL.VERSION_REQUIRED");return;}
  if(d.ExponentialTightening is not{} e||e.SeedDistance!=.5m||e.MilestoneDistance!=5m||e.MinimumWidth!=MinimumExponentialWidth(originalWidth))throw new InvalidDataException("ES_DAILY.EXPONENTIAL.PARAMETERS_CHANGED");
  if(!d.Activated){if(e.ActivationAnchor is not null||e.ActivationField is not null||e.Stage!=0||e.CurrentWidth!=originalWidth)throw new InvalidDataException("ES_DAILY.EXPONENTIAL.UNACTIVATED_CHECKPOINT_CHANGED");return;}
  if(e.ActivationAnchor is not{} activation||activation<=0||activation%.25m!=0||d.ExtremeAnchor is not{} highest||highest<activation)throw new InvalidDataException("ES_DAILY.EXPONENTIAL.ACTIVATION_CHANGED");
  if(e.ActivationField is not{} original||!ValidField(original,state.LastObservationAvailableNs??0,state.SourceAvailabilityBasis)||original.NativeMode!=7||original.Direction!=1||original.Price!=activation||original.EventNs<state.FillNs||original.EventNs>state.LastNs||d.LastExtremeField is not{} last||original.SourceEpoch!=last.SourceEpoch||original.SourceOrdinal>last.SourceOrdinal)
   throw new InvalidDataException("ES_DAILY.EXPONENTIAL.ORIGINAL_ACTIVATION_CHANGED");
  var expected=ExponentialWidth(originalWidth,activation,highest);
  if(e.Stage!=expected.Stage||e.CurrentWidth!=expected.Width||d.ActiveStop!=Math.Max(d.CostCoveredFloor,highest-expected.Width))throw new InvalidDataException("ES_DAILY.EXPONENTIAL.CHECKPOINT_CHANGED");
 }
}
