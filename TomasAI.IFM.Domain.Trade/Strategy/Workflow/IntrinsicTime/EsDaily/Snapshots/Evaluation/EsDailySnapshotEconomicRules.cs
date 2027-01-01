using System.Globalization;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyDecisionExplanation;
using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

public enum EsDailyOpportunityDisposition { Waiting, ExcludedClosed, MissedClosed, Candidate, InputUnavailable }
/// <summary>Provisional economic evidence, never a Selected decision or financial authority.</summary>
public sealed record EsDailyEconomicAssessment(bool? Candidate,string ReasonCode,string Explanation,int WaveDirection,int OrderDirection,EsDailyOpportunityDisposition Disposition,decimal? EntryFraction=null,decimal? LogicalTarget=null,string? MissingField=null,EsDailySelectedNativeEntry? NativeEntry=null,ImmutableArray<EsDailyCheck> Checks=default);
/// <summary>The shared C# economic projection. No clocks, latest reads, parameter lookup or financial I/O.</summary>
public static class EsDailySnapshotEconomicRules
{
 public static EsDailyEconomicAssessment Assess(EsDailyStrategySnapshot s)=>AssessCore(s,null);
 internal static EsDailyEconomicAssessment AssessCore(EsDailyStrategySnapshot s,EsDailyRuntimeBusinessContext? runtime)
 {
  long Int(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Int(f,path):runtime.EconomicInt(f,path);
  double Float(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Float(f,path):runtime.EconomicFloat(f,path);
  decimal Decimal(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Decimal(f,path):runtime.EconomicDecimal(f,path);
  double Number(EsDailyField<EsDailyNumber> f,string path)=>Read(f,path).NumericType==EsDailyNumericType.Decimal?(double)Decimal(f,path):Float(f,path);
  bool Occurred(EsDailyField<EsDailyEventFact> f,long ordinal,string path)=>f.Status==EsDailyFieldStatus.NotObserved&&f.KnownThroughWatermark is not null?false:Int(Read(f,path).SourceOrdinal,path+".SourceOrdinal")<=ordinal;

  var code=s.Identity.StrategyCode;var up=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;var order=code==EsDailyStrategyCode.MorningBull?1:-1;
  var checks=ImmutableArray.CreateBuilder<EsDailyCheck>();
  void Check(string rule,string text,object actual,object required)=>AddCheck(checks,rule,text,actual,required,runtime);
  EsDailyEconomicAssessment Result(bool? candidate,string reason,string text,EsDailyOpportunityDisposition disposition,decimal? fraction=null,decimal? target=null,string? missing=null){
   var evidence=checks.ToImmutable();var unused=new List<string>{"TS.ENTRY_GEOMETRY"};
   if(code==EsDailyStrategyCode.MorningBull)unused.AddRange(["MB.GUARD_VWAP_Q80","MB.GUARD_RETURN_Q80","MB.GUARD_ATR_Q40","MB.GUARD_EFFICIENCY_Q40","MB.FIRST15_DOWNSIDE"]);
   if(code!=EsDailyStrategyCode.MorningBear&&!evidence.Any(c=>c.RuleCode=="TS.PRESSURE_INPUTS"))unused.AddRange(["TS.PRESSURE_FAILURE_STATE","TS.PRESSURE_ACTIVITY","TS.PRESSURE_EFFICIENCY"]);
   foreach(var rule in unused)if(!evidence.Any(c=>c.RuleCode==rule))evidence=evidence.Add(new(rule,"NotPerformed","Not evaluated after "+reason+": "+text,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.String(rule),[]));
   return new(candidate,reason,text,up?1:-1,order,disposition,fraction,target,missing,Checks:evidence);
  }
  var firstEventReached=false;
  try{
   var wave=Wave(s);var dc=Read(wave.Dc,"Wave.Dc");var ordinal=Int(Read(s.ObservationCut,"ObservationCut").SourceOrdinal,"ObservationCut.SourceOrdinal");
   Check("TS.NATIVE_ORDINAL","Require a genuine later source observation after native DC.",new{signalOrdinal=ordinal,dcOrdinal=dc.SourceOrdinal},new{relation="signalOrdinal > dcOrdinal"});
   var dcOrdinal=Int(dc.SourceOrdinal,"Wave.Dc.SourceOrdinal");
   if(ordinal<=dcOrdinal)return Result(false,"TS.WAITING_SUBSEQUENT_SOURCE",ordinal==dcOrdinal?$"No Trade. This {Scope(s)} signal establishes a new {(wave.Direction.Value=="Up"?"upward":wave.Direction.Value=="Down"?"downward":"direction unavailable")} directional change at {Value(dc.Price)}; signal and DC observation are both {ordinal}, so a later market observation is required before entry testing.":$"{Scope(s)} no trade. Signal observation {ordinal} predates DC observation {Value(dc.SourceOrdinal)} at {Value(dc.Price)}; entry requires an observation after the DC.",EsDailyOpportunityDisposition.Waiting);
   if(Occurred(wave.Replacement,ordinal,"Wave.Replacement"))return Result(false,"TS.WAVE_REPLACED",$"{Scope(s)} no trade. A replacement wave was observed at row {Value(wave.Replacement.Value?.SourceOrdinal)} before entry row {ordinal}; entry requires the original wave to remain active.",EsDailyOpportunityDisposition.ExcludedClosed);
   var morning=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.MorningBear;
   if(morning&&Occurred(wave.FirstExtension,ordinal,"Wave.FirstExtension"))return Result(false,"TS.EXTENSION_PRECEDENCE",$"{Scope(s)} no trade. The first extension already occurred at row {Value(wave.FirstExtension.Value?.SourceOrdinal)} by source row {ordinal}; morning entry must occur before that extension.",EsDailyOpportunityDisposition.ExcludedClosed);
   decimal? fraction=null;EsDailyField<EsDailyEventFact> first;
   if(code==EsDailyStrategyCode.MorningBull){
    var p=Read(s.MorningBull,"MorningBull");var f=Read(p.Features,"MorningBull.Features");var q=Read(p.Guard,"MorningBull.Guard");
    var vwap=Float(f.VwapDistanceT,"Features.VwapDistanceT");var qVwap=Float(q.VwapQ80,"Guard.VwapQ80");
    Check("MB.GUARD_VWAP_Q80","Strict VWAP Q80 excess is the first joint-exclusion predicate.",new{f.VwapDistanceT},new{q.VwapQ80,comparison=">"});
    if(EsDailyCalculations.MorningStrictQ80Excess(vwap,qVwap)){
     var rth=Float(f.RthReturnT,"Features.RthReturnT");var qRth=Float(q.RthReturnQ80,"Guard.RthReturnQ80");
     Check("MB.GUARD_RETURN_Q80","Only strict VWAP excess requires the second joint-exclusion predicate.",new{f.RthReturnT},new{q.RthReturnQ80,comparison=">"});
     if(EsDailyCalculations.MorningOverextended(vwap,rth,qVwap,qRth))return Result(false,"MB.GUARD_OVEREXTENSION",$"{Scope(s)} no trade. VWAP distance {N(vwap)} > Q80 {N(qVwap)} and RTH return {N(rth)} > Q80 {N(qRth)}; both overextension exclusions are true.",EsDailyOpportunityDisposition.ExcludedClosed);
    }else NotPerformed(checks,"MB.GUARD_RETURN_Q80","VWAP is not strictly above Q80, so joint overextension is false without reading return.");
    var atr=Float(f.AtrRatio,"Features.AtrRatio");var qAtr=Float(q.AtrQ40,"Guard.AtrQ40");
    Check("MB.GUARD_ATR_Q40","ATR ratio qualifies inclusively at Q40.",new{f.AtrRatio},new{q.AtrQ40,comparison=">="});
    if(EsDailyCalculations.MorningQ40Qualifies(atr,qAtr)){
     var efficiency=Float(f.ReversalEfficiency,"Features.ReversalEfficiency");var qEfficiency=Float(q.EfficiencyQ40,"Guard.EfficiencyQ40");
     Check("MB.GUARD_EFFICIENCY_Q40","Qualified ATR requires inclusive efficiency Q40 for fraction .15.",new{f.ReversalEfficiency},new{q.EfficiencyQ40,comparison=">="});
     fraction=EsDailyCalculations.MorningBaseFraction(atr,efficiency,qAtr,qEfficiency);
    }else{fraction=.25m;NotPerformed(checks,"MB.GUARD_EFFICIENCY_Q40","ATR ratio below Q40 already determines fraction .25.");}
    if(fraction==.15m&&wave.First15Crossing.Status==EsDailyFieldStatus.Present){
     var downside=Float(f.First15DownsideT,"Features.First15DownsideT");var qDownside=Float(q.DownsideQ60,"Guard.DownsideQ60");
     Check("MB.FIRST15_DOWNSIDE","Only the first-.15 path consults downside; strict excess changes fraction to .25.",new{f.First15DownsideT},new{q.DownsideQ60,comparison=">"});
     fraction=EsDailyCalculations.MorningDownsideFraction(fraction.Value,downside,qDownside);
    }else NotPerformed(checks,"MB.FIRST15_DOWNSIDE","Downside is unused unless base fraction is .15 and its first crossing exists.");
    first=fraction==.15m?wave.First15Crossing:wave.First25Crossing;
   }else if(code==EsDailyStrategyCode.MorningBear){fraction=.5m;first=wave.FirstHalfCrossing;}else first=wave.FirstExtension;
   Check("TS.CHOSEN_FIRST_EVENT","Chosen native event and fraction are explicit; no later reconstruction.",new{fraction=ExactFraction(fraction),status=first.Status.ToString()},new{requiredOrdinal=ordinal,eventKind=morning?"FirstCrossing":"FirstExtension"});
   if(first.Status==EsDailyFieldStatus.NotObserved&&first.KnownThroughWatermark is not null)return Result(false,"TS.WAITING_FIRST_EVENT",$"{Scope(s)} no trade. The first {(morning?N(fraction!.Value*100)+"% DC crossing":"native "+(up?"upward":"downward")+" extension")} has not occurred through source row {ordinal}; entry requires that first event on the current row.",EsDailyOpportunityDisposition.Waiting,fraction);
   var firstOrdinal=Int(Read(first,"Wave.RequiredFirstEvent").SourceOrdinal,"Wave.RequiredFirstEvent.SourceOrdinal");
   if(firstOrdinal<ordinal)return Result(false,"TS.MISSED_FIRST_EVENT",$"{Scope(s)} no trade. The required first event was on source row {firstOrdinal}, before current row {ordinal}; entry requires first-event row = current row, with no retry of a missed event.",EsDailyOpportunityDisposition.MissedClosed,fraction);
   if(firstOrdinal>ordinal)throw new Missing("Wave.RequiredFirstEvent.Causality");
   firstEventReached=true;
   // The native first-event tuple owns the original executable observation price.
   // General ITI IntrinsicPrice is independently captured binary64 intent data, not a replacement trade price.
   var price=Decimal(Read(first,"Wave.RequiredFirstEvent").Price,"Wave.RequiredFirstEvent.Price");var dcPrice=Decimal(dc.Price,"Wave.Dc.Price");var threshold=Number(wave.LockedThreshold,"Wave.LockedThreshold");
   Check("TS.ENTRY_GEOMETRY","Actual decimal native-event price and locked threshold preserve original operation order.",new{price=first.Value!.Price,dcPrice=dc.Price,threshold=wave.LockedThreshold},new{fraction=ExactFraction(fraction),waveDirection=up?"Up":"Down",orderDirection=order});
   if(threshold<=0||!up&&threshold!=15)throw new Missing("Wave.LockedThreshold.TargetClock");
   if(code==EsDailyStrategyCode.MorningBull&&(double)price<(double)dcPrice+(double)fraction!.Value*threshold)return Result(false,"MB.CROSSING_GEOMETRY",$"{Scope(s)} no trade. Native crossing price {N(price)} is below DC {N(dcPrice)} + {N(fraction!.Value)} × locked threshold {N(threshold)}; entry requires price >= that boundary.",EsDailyOpportunityDisposition.MissedClosed,fraction);
   if(code==EsDailyStrategyCode.MorningBear){
    if(threshold!=15||(double)price>(double)dcPrice-.5*threshold)return Result(false,"MBE.CROSSING_GEOMETRY",$"{Scope(s)} no trade. Native crossing price {N(price)}, DC {N(dcPrice)}, locked threshold {N(threshold)}; entry requires the fixed 15-point clock and price <= DC - 7.5 points.",EsDailyOpportunityDisposition.MissedClosed,fraction);
    var atr=Read(Read(s.MorningBear,"MorningBear").SignalIndicators,"MorningBear.SignalIndicators").Atr14;Check("MBE.SIGNAL_ATR","Only Morning Bear applies the inclusive signal-time ATR14 threshold.",new{atr14=atr},new{minimum=10,comparison=">="});if(Float(atr,"MorningBear.SignalIndicators.Atr14")<10)return Result(false,"MBE.ATR_BELOW10",$"{Scope(s)} no trade. Five-minute signal ATR14 is {Value(atr)} points at the first crossing; entry requires ATR14 >= 10 points.",EsDailyOpportunityDisposition.MissedClosed,fraction);
   }else{var pressure=Pressure(s,checks,runtime,out var pressureText);Check("TS.PRESSURE_OUTCOME","Actual pressure assessment outcome retained without recalculation.",new{keep=pressure.Keep,reason=pressure.Reason},new{evidence="ActualReturnedPressureAssessment.v1"});if(!pressure.Keep)return Result(false,"TS."+pressure.Reason,$"{Scope(s)} no trade. {pressureText}",EsDailyOpportunityDisposition.MissedClosed,fraction);}
   if(Read(Read(s.PriorContext,"PriorContext").KnownConsumed,"PriorContext.KnownConsumed").Value)return Result(false,"TS.OPPORTUNITY_CONSUMED",$"{Scope(s)} no trade. This native wave is already marked consumed; entry requires an unconsumed opportunity, so another order is not requested.",EsDailyOpportunityDisposition.MissedClosed,fraction);
   var logical=code==EsDailyStrategyCode.MorningBull?EsDailyCalculations.MorningBullLogicalEntryCap(dcPrice,threshold):code==EsDailyStrategyCode.AfternoonBullFade?(decimal?)((dcPrice+price)/2):null;
   var provisional=Result(true,"TS.PROVISIONAL_CANDIDATE",$"{Scope(s)} economic candidate. First-event row {ordinal} has price {N(price)}, DC {N(dcPrice)}, locked threshold {N(threshold)}{(fraction is{} chosen?", entry fraction "+N(chosen):"")}; group selection must still establish one eligible candidate and claim this wave once.",EsDailyOpportunityDisposition.Candidate,fraction,logical);
   if(runtime is not null){runtime.NativeEntry=new(ordinal,price,fraction,logical,up?1:-1,order);return provisional;}
   return provisional with{NativeEntry=new(s.SnapshotHash!,ordinal,price,fraction,logical,up?1:-1,order)};
  }catch(Missing missing){return Result(null,"TS.INPUT_UNAVAILABLE",$"{Scope(s)} strategy error. Captured input {missing.Path} is unavailable or unusable; entry requires that exact fact at the current source cut, so no candidate can be selected.",firstEventReached?EsDailyOpportunityDisposition.MissedClosed:EsDailyOpportunityDisposition.InputUnavailable,missing:missing.Path);}
 }
 static EsDailyEligibility Pressure(EsDailyStrategySnapshot s,ImmutableArray<EsDailyCheck>.Builder checks,EsDailyRuntimeBusinessContext? runtime,out string explanation){
  explanation="Pressure facts are unavailable.";
  long Int(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Int(f,path):runtime.EconomicInt(f,path);
  double Float(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Float(f,path):runtime.EconomicFloat(f,path);

  var p=s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>Read(Read(s.MorningBull,"MorningBull").Pressure,"MorningBull.Pressure"),EsDailyStrategyCode.AfternoonBullFade=>Read(Read(s.AfternoonBullFade,"AfternoonBullFade").Pressure,"AfternoonBullFade.Pressure"),_=>Read(Read(s.AfternoonBearExtension,"AfternoonBearExtension").Pressure,"AfternoonBearExtension.Pressure")};
  var h=s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>Read(Read(s.MorningBull,"MorningBull").History,"MorningBull.History"),EsDailyStrategyCode.AfternoonBullFade=>Read(Read(s.AfternoonBullFade,"AfternoonBullFade").History,"AfternoonBullFade.History"),_=>Read(Read(s.AfternoonBearExtension,"AfternoonBearExtension").History,"AfternoonBearExtension.History")};
  var expected=Read(h.ExpectedSessions,"History.ExpectedSessions").Items;var actual=Read(h.EligibleSessions,"History.EligibleSessions").Items;
  if(Read(h.ClockId,"History.ClockId")!=Read(Wave(s).ClockId,"Wave.ClockId")||Read(h.Direction,"History.Direction")!=Read(Wave(s).Direction,"Wave.Direction"))throw new Missing("History.TargetClockAndDirection");
  foreach(var item in expected){var id=Read(item.SessionId,"History.ExpectedSession.Id");if(!actual.Any(x=>Read(x.SessionId,"History.EligibleSession.Id")==id&&Read(x.Complete,"History.EligibleSession.Complete").Value))throw new Missing("History.ExpectedSession."+id);}
  var qualification=Read(p.Qualification,"Pressure.Qualification");if(qualification is not ("Qualified" or "Unqualified"))throw new Missing("Pressure.KnownQualification");
  var historyQualified=Read(h.Qualified??new(),"History.Qualified").Value;
  var priorSessions=Int(h.PriorSessions??new(),"History.PriorSessions");if(priorSessions is <0 or >5)throw new Missing("History.PriorSessions.ValidSourceCount");
  double? Captured(EsDailyField<EsDailyNumber> field,string path,bool required)=>field.Status==EsDailyFieldStatus.Present?Float(field,path):required||field.Status==EsDailyFieldStatus.SourceFault?throw new Missing(path):null;
  var activity=Captured(p.Activity,"Pressure.Activity",qualification=="Qualified");var efficiency=Captured(p.Efficiency,"Pressure.Efficiency",qualification=="Qualified");var severity=Captured(h.FailureSeverity,"History.FailureSeverity",historyQualified);
  AddCheck(checks,"TS.PRESSURE_INPUTS","Separate source PV qualification and H2 qualification feed the existing reference-compatible calculator.",new{priceVolumeQualified=qualification=="Qualified",historyQualified,priorSessions,activity=p.Activity,efficiency=p.Efficiency,failureSeverity=h.FailureSeverity},new{calculator="EsDailyCalculations.FailureConditionedPressure"},runtime);
  var up=s.Identity.StrategyCode is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
  var assessed=EsDailyCalculations.FailureConditionedPressure(new(up?1:-1,s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull?1:-1,qualification=="Qualified",historyQualified,activity,efficiency,severity));
  explanation=assessed.Reason switch{
   "RejectContinuationPoorWaveProgress"=>$"Failure severity {N(severity!.Value)} >= 0.5 and relative activity {N(activity!.Value)} >= 1 activate the pressure filter; continuation efficiency {N(efficiency!.Value)} must exceed 0.10.",
   "RejectFadeStrongWavePressure"=>$"Failure severity {N(severity!.Value)} >= 0.5 and relative activity {N(activity!.Value)} >= 1 activate the pressure filter; fade efficiency {N(efficiency!.Value)} must be below 0.50.",
   _=>$"Pressure outcome={assessed.Reason}; PV qualified={qualification}, history qualified={historyQualified}, prior sessions={priorSessions}, activity={(activity is{} a?N(a):"unavailable")}, efficiency={(efficiency is{} e?N(e):"unavailable")}, failure severity={(severity is{} f?N(f):"unavailable")}."};
  return assessed;
 }
 static void NotPerformed(ImmutableArray<EsDailyCheck>.Builder checks,string code,string reason)=>checks.Add(new(code,"NotPerformed",reason,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.String(code),[]));
 static EsDailyCanonicalValue ExactFraction(decimal? value)=>value is {} v?new EsDailyCanonicalValue.Decimal(v.ToString(CultureInfo.InvariantCulture)):new EsDailyCanonicalValue.Null();
 static void AddCheck(ImmutableArray<EsDailyCheck>.Builder checks,string code,string text,object actual,object required,EsDailyRuntimeBusinessContext? runtime=null){if(runtime is not null){runtime.AddCheck(code,"Performed",text,actual,required,[]);checks.Add(new(code,"Performed",text,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.Null(),[]));}else checks.Add(new(code,"Performed",text,EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(actual,EsDailySnapshotJson.CreateOptions())),EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(required,EsDailySnapshotJson.CreateOptions())),[]));}
 internal static EsDailyWaveFacts Wave(EsDailyStrategySnapshot s)=>s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>Read(Read(s.MorningBull,"MorningBull").Wave,"MorningBull.Wave"),EsDailyStrategyCode.MorningBear=>Read(Read(s.MorningBear,"MorningBear").Wave,"MorningBear.Wave"),EsDailyStrategyCode.AfternoonBullFade=>Read(Read(s.AfternoonBullFade,"AfternoonBullFade").Wave,"AfternoonBullFade.Wave"),_=>Read(Read(s.AfternoonBearExtension,"AfternoonBearExtension").Wave,"AfternoonBearExtension.Wave")};
 static bool Occurred(EsDailyField<EsDailyEventFact> f,long ordinal,string path)=>f.Status==EsDailyFieldStatus.NotObserved&&f.KnownThroughWatermark is not null?false:Int(Read(f,path).SourceOrdinal,path+".SourceOrdinal")<=ordinal;
 internal static T Read<T>(EsDailyField<T> f,string path)where T:class=>f.Status==EsDailyFieldStatus.Present&&f.Value is not null?f.Value:throw new Missing(path);
 internal static long Int(EsDailyField<EsDailyNumber> f,string path){var n=Read(f,path);return n.NumericType==EsDailyNumericType.Int64&&long.TryParse(n.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var v)?v:throw new Missing(path);}
 internal static decimal Decimal(EsDailyField<EsDailyNumber> f,string path){var n=Read(f,path);return n.NumericType==EsDailyNumericType.Decimal&&decimal.TryParse(n.ExactText,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)?v:throw new Missing(path);}
 internal static double Number(EsDailyField<EsDailyNumber> f,string path)=>Read(f,path).NumericType==EsDailyNumericType.Decimal?(double)Decimal(f,path):Float(f,path);
 internal static double Float(EsDailyField<EsDailyNumber> f,string path){var n=Read(f,path);if(n.NumericType!=EsDailyNumericType.Float64||!ulong.TryParse(n.BitsHex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits))throw new Missing(path);var v=BitConverter.UInt64BitsToDouble(bits);return double.IsFinite(v)?v:throw new Missing(path);}
 internal sealed class Missing(string path):Exception("Required captured input is unavailable: "+path){public string Path=>path;}
}





