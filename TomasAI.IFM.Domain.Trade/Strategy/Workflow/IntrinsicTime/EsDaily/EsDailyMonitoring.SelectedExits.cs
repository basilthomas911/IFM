using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public static partial class EsDailyMonitoring
{
 static EsDailyMorningBullDualStop StartDual(EsDailyFrozenFillExitFacts? facts,decimal fill,long fillNs)
 {
  if(facts is null)throw new ArgumentException("ES_DAILY.DUAL.ACTUAL_FILL_FACTS_REQUIRED");
  ValidateFillFacts(facts,fillNs);
  return new(facts,decimal.Ceiling((decimal)facts.Indicators.Atr14/.25m)*.25m,
   fill+decimal.Ceiling(facts.RoundTripCostUsd/12.5m)*.25m,false,null,null,null,null);
 }
 static void ValidateFillFacts(EsDailyFrozenFillExitFacts facts,long fillNs)
 {
  var i=facts.Indicators;
  if(facts.ActualFillNs!=fillNs||facts.IndicatorTimeframe!=EsDailyExitPolicyVersions.FillAtrTimeframe||i is null||!double.IsFinite(i.Atr14)||i.Atr14<=0||i.Atr14>(double)decimal.MaxValue||i.AtrEventLogId<=0||i.BarEndNs<=0||i.BarEndNs%300_000_000_000L!=0||i.PublishedNs<i.BarEndNs||i.PublishedNs>fillNs||facts.RoundTripCostUsd<0||string.IsNullOrWhiteSpace(facts.CostModelId)||string.IsNullOrWhiteSpace(facts.CostPriceBasis))
   throw new InvalidDataException("ES_DAILY.DUAL.FILL_ATR_OR_COST_PROVENANCE_INVALID");
 }
 static bool ValidField(EsDailyTrendExtremeField f,long now,string? basis=null)
  =>f.SourceEpoch!=Guid.Empty&&f.SourceOrdinal>0&&f.ObservationId!=Guid.Empty&&f.Price>0&&f.Price%.25m==0&&f.EventNs>0&&f.AvailableNs>0&&f.AvailableNs<=now&&f.AvailabilityBasis==(basis??EsDailyExitPolicyVersions.OriginalSourceReceiptAvailability)&&f.NativeMode is 1 or 2 or 7&&f.Direction is -1 or 1;
 static void ValidateSelected(EsDailyPositionMonitoring state)
 {
  if(EsDailyExitPolicyVersions.IsEntryThresholdDual(state.ExitPolicyVersion)){ValidateEntryThresholdDual(state);return;}
  if(state.ExitPolicyVersion is null){if(state.MorningBullDualStop is not null)throw new InvalidDataException("ES_DAILY.DUAL.VERSION_REQUIRED");return;}
  if(state.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750){if(state.Policy!=EsDailyPolicyIds.MorningBear||state.MorningBullDualStop is not null)throw new InvalidDataException("ES_DAILY.SELECTED_EXIT_VERSION_INVALID");return;}
  if(state.ExitPolicyVersion!=EsDailyExitPolicyVersions.MorningBullDual||state.Policy!=EsDailyPolicyIds.Morning||state.MorningBullDualStop is not{} d||state.CashDrawdown is not null||d.FillFacts is null||d.EntryThresholdFacts is not null||d.FrozenEntryThresholdDistance is not null||d.ExponentialTightening is not null)
   throw new InvalidDataException("ES_DAILY.SELECTED_EXIT_VERSION_INVALID");
  ValidateFillFacts(d.FillFacts,state.FillNs);
  if(d.FrozenAtrDistance!=decimal.Ceiling((decimal)d.FillFacts.Indicators.Atr14/.25m)*.25m||d.CostCoveredFloor!=state.FillPrice+decimal.Ceiling(d.FillFacts.RoundTripCostUsd/12.5m)*.25m||
   (d.Activated?d.ActivationOrdinal is null||d.ActivationOrdinal>state.LastOrdinal||d.ExtremeAnchor is not{} anchor||anchor<=0||anchor%.25m!=0||d.ActiveStop is not{} stop||stop<d.CostCoveredFloor||stop<anchor-d.FrozenAtrDistance||stop%.25m!=0||d.LastExtremeField is not{} last||!ValidField(last,state.LastObservationAvailableNs??0,state.SourceAvailabilityBasis)||last.EventNs>state.LastNs||anchor<last.Price
    :d.ActivationOrdinal is not null||d.ExtremeAnchor is not null||d.ActiveStop is not null||d.LastExtremeField is not null))
   throw new InvalidDataException("ES_DAILY.DUAL.CHECKPOINT_INVALID");
 }
 static EsDailyPositionMonitoring ObserveDual(EsDailyPositionMonitoring state,EsDailyMonitoringFrame frame,string hash)
 {
  var d=state.MorningBullDualStop!;var distance=DualDistance(state);var extreme=Math.Max(state.Extreme,frame.Price);var stop=state.Stop;
  var availability=Math.Max(state.LastObservationAvailableNs??0,frame.ObservationAvailableNs??0);var unavailable=frame.SourceUnqualified||frame.TrendExtremeCoverage!=(state.SourceAvailabilityBasis==EsDailyExitPolicyVersions.PreparedSourceAvailability?EsDailyExitPolicyVersions.CompletePreparedTrendExtremeCoverage:EsDailyExitPolicyVersions.CompleteTrendExtremeCoverage)||frame.ObservationAvailableNs is null;
  string? reason=state.ExitReason;
  if(!d.Activated){
   stop=extreme-state.TrailDistance;
   // Original raw full-T stop wins over activation and session cutoff on the same observation.
   if(frame.Price<=stop)reason??="PLAN.ES_DAILY.TRAILING_STOP";
   else if(frame.BullExtension&&frame.BullDirection==1){
    if(unavailable||frame.TrendExtremeField is not{} activation||!ValidField(activation,availability,state.SourceAvailabilityBasis)||activation.EventNs!=frame.EventNs||activation.Price!=frame.Price||activation.Direction!=1)
     unavailable=true;
    else{stop=Math.Max(d.CostCoveredFloor,activation.Price-distance);d=d with{Activated=true,ActivationOrdinal=frame.Ordinal,ExtremeAnchor=activation.Price,ActiveStop=stop,LastExtremeField=activation,ExponentialTightening=d.ExponentialTightening is{} e?e with{ActivationAnchor=activation.Price,ActivationField=activation}:null};}
   }
  }else if(frame.TrendExtremeField is{} field){
   var previous=d.LastExtremeField!;
   if(unavailable||!ValidField(field,availability,state.SourceAvailabilityBasis)||field.EventNs>frame.EventNs||field.SourceEpoch!=previous.SourceEpoch||field.SourceOrdinal<previous.SourceOrdinal||field.SourceOrdinal==previous.SourceOrdinal&&field!=previous)
    unavailable=true;
   else{
    var anchor=Math.Max(d.ExtremeAnchor!.Value,field.Price);
    var exponential=d.ExponentialTightening;
    if(exponential is not null){var current=ExponentialWidth(distance,exponential.ActivationAnchor!.Value,anchor);exponential=exponential with{Stage=current.Stage,CurrentWidth=current.Width};distance=current.Width;}
    stop=Math.Max(stop,anchor-distance);
    d=d with{ExtremeAnchor=anchor,ActiveStop=stop,LastExtremeField=field,ExponentialTightening=exponential};
   }
  }
  if(d.Activated&&frame.Price<=stop)reason??=state.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050?"PLAN.ES_DAILY.EXPONENTIAL_ENTRY_THRESHOLD":stop==d.CostCoveredFloor?"PLAN.ES_DAILY.DUAL_COST_FLOOR":EsDailyExitPolicyVersions.IsEntryThresholdDual(state.ExitPolicyVersion)?"PLAN.ES_DAILY.DUAL_ENTRY_THRESHOLD":"PLAN.ES_DAILY.DUAL_ENTRY_ATR";
  if(unavailable)reason??="ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE";
  if(DateTime.UnixEpoch.AddTicks(frame.EventNs/100)>=state.FlattenUtc)reason??="PLAN.ES_DAILY.SESSION_FLATTEN";
  return state with{Extreme=extreme,Stop=stop,MorningBullDualStop=d,LastOrdinal=frame.Ordinal,LastNs=frame.EventNs,LastPrice=frame.Price,LastFrameHash=hash,LastObservationAvailableNs=availability,
   ExitReason=reason,ExitOrdinal=state.ExitReason is null&&reason is not null?frame.Ordinal:state.ExitOrdinal,ExitNs=state.ExitReason is null&&reason is not null?frame.EventNs:state.ExitNs};
 }
}
