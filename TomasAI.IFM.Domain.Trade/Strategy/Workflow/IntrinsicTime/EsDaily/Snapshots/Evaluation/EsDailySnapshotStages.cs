using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyDecisionExplanation;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

public sealed record EsDailyStageAssessment(EsDailyBusinessDecision Decision,string ReasonCode,string Explanation,ImmutableArray<EsDailyCheck> Checks,string? MissingField=null);
public interface IEsDailySnapshotMarketPolicy { EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot); }
public interface IEsDailySnapshotSelectionBinding
{
 ValueTask<EsDailyOperatorResult> ResolveAsync(EsDailyStrategySnapshot snapshot,EsDailyEconomicAssessment? assessment,ImmutableArray<EsDailyOperatorResult> priorResults,CancellationToken cancellationToken);
 // Group participation metadata only: a terminal target never executes Selection or waits for its peers.
 ValueTask ObserveTerminalAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualPrefix,CancellationToken cancellationToken)=>ValueTask.CompletedTask;
 ValueTask ObserveWorkflowFailureAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualPrefix,EsDailySnapshotObserverFailure failure,CancellationToken cancellationToken)=>ValueTask.CompletedTask;
}
public interface IEsDailySnapshotCompositionPolicy { EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult actualSelection); }
public interface IEsDailySnapshotRiskPolicy { EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult actualComposition); }

public static class EsDailySnapshotStages
{
 public static EsDailyStageAssessment Regime(EsDailyStrategySnapshot s)=>RegimeCore(s,null);
 internal static EsDailyStageAssessment RegimeCore(EsDailyStrategySnapshot s,EsDailyRuntimeBusinessContext? runtime)
 {
  long Int(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Int(f,path):runtime.EconomicInt(f,path);
  double Float(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotEconomicRules.Float(f,path):runtime.EconomicFloat(f,path);

  var checks=ImmutableArray.CreateBuilder<EsDailyCheck>();
  void Check(string code,string explanation,object actual,object required){if(runtime is not null){runtime.AddCheck(code,"Performed",explanation,actual,required,[]);checks.Add(new(code,"Performed",explanation,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.Null(),[]));}else checks.Add(new(code,"Performed",explanation,EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(actual,EsDailySnapshotJson.CreateOptions())),EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(required,EsDailySnapshotJson.CreateOptions())),[]));}
  EsDailyStageAssessment Finish(EsDailyBusinessDecision decision,string code,string explanation,string? missing=null){var result=Decision(decision,code,explanation,missing);var evaluated=checks.ToImmutable();foreach(var rule in new[]{"RD.ORIGINAL_SIGNAL_WINDOW","RD.ENABLED","RD.NATIVE_WAVE","RD.DC_EMA"})if(!evaluated.Any(c=>c.RuleCode==rule))evaluated=evaluated.Add(new(rule,"NotPerformed","Not evaluated after "+code+": "+explanation,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.String(rule),[]));return result with{Checks=evaluated.AddRange(result.Checks)};}
  try{
   var session=Read(s.InstrumentSession,"InstrumentSession");
   var trading=Read(session.IsTradingSession,"InstrumentSession.IsTradingSession").Value;Check("RD.SESSION","Captured calendar session applicability.",new{isTradingSession=trading},new{isTradingSession=true});
   if(!trading)return Finish(EsDailyBusinessDecision.NotApplicable,"RD.SESSION_CLOSED",$"{Scope(s)} no trade. Captured session {session.ValueDate.Value??"date unavailable"} is closed. Required an open trading session; No Trade.");
   var ns=Int(Read(s.ObservationCut,"ObservationCut").SignalCreatedNs,"ObservationCut.SignalCreatedNs");var target=s.Identity.StrategyCode.ToString();
   var windows=Read(session.Windows,"InstrumentSession.Windows").Items.Where(w=>Read(w.WindowId,"Window.WindowId")==target||Read(w.WindowId,"Window.WindowId").StartsWith(target+".",StringComparison.Ordinal)).ToArray();
   if(windows.Length==0)throw new Missing("InstrumentSession.Windows.ForTarget");
   Check("RD.ORIGINAL_SIGNAL_WINDOW","Original signal creation, never receiver time, determines the target horizon.",new{signalCreatedNs=ns},new{windows=windows.Select(w=>new{id=w.WindowId.Value,startInclusiveNs=Int(w.StartNs,"Window.StartNs"),endExclusiveNs=Int(w.EndNs,"Window.EndNs")}).ToArray()});
   var matchedWindow=windows.FirstOrDefault(w=>ns>=Int(w.StartNs,"Window.StartNs")&&ns<Int(w.EndNs,"Window.EndNs"));
   if(matchedWindow is null)return Finish(EsDailyBusinessDecision.NotApplicable,"RD.OUTSIDE_ENTRY_WINDOW",$"{Scope(s)} no trade. Signal generated {Time(ns)} is outside its entry window. Required {string.Join(" or ",windows.Select(w=>$"[{Time(Int(w.StartNs,"Window.StartNs"))}, {Time(Int(w.EndNs,"Window.EndNs"))})"))} (start included, end excluded); No Trade.");
   if(s.Configuration.Status!=EsDailyFieldStatus.Present||s.Configuration.Value?.Enabled.Status!=EsDailyFieldStatus.Present)return Finish(EsDailyBusinessDecision.ConfigurationUnavailable,"RD.ENABLED_UNAVAILABLE",$"{Scope(s)} strategy error. Configuration status={s.Configuration.Status}, enabled status={s.Configuration.Value?.Enabled.Status.ToString()??"absent"}. Required a captured enabled/disabled value; Strategy Error.");
   var enabled=Read(s.Configuration.Value.Enabled,"Configuration.Enabled").Value;Check("RD.ENABLED","Captured target enablement.",new{enabled},new{enabled=true});
   if(!enabled)return Finish(EsDailyBusinessDecision.NotApplicable,"RD.TARGET_DISABLED",$"{Scope(s)} no trade. Captured Enabled=false; Required Enabled=true at {Time(ns)}; No Trade.");
   var waveField=s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>Read(s.MorningBull,"MorningBull").Wave,EsDailyStrategyCode.MorningBear=>Read(s.MorningBear,"MorningBear").Wave,EsDailyStrategyCode.AfternoonBullFade=>Read(s.AfternoonBullFade,"AfternoonBullFade").Wave,_=>Read(s.AfternoonBearExtension,"AfternoonBearExtension").Wave};
   if(waveField.Status==EsDailyFieldStatus.NotObserved){
    var absence=waveField.KnownThroughWatermark??throw new Missing("Wave.CertifiedAbsenceWatermark");var cut=Read(s.ObservationCut,"ObservationCut");
    var ordinal=Int(cut.SourceOrdinal,"ObservationCut.SourceOrdinal");var eventNs=Int(cut.ExchangeEventNs,"ObservationCut.ExchangeEventNs");var available=Int(absence.AvailableNs,"Wave.Absence.AvailableNs");
    if(Read(absence.SourceId,"Wave.Absence.SourceId")!="ES.Daily.CertifiedNativeWaveAbsence.v1"||Read(absence.SourceVersion,"Wave.Absence.SourceVersion")!="ES.Daily.CertifiedNativeWaveAbsence.v1"||Int(absence.EventNs,"Wave.Absence.EventNs")!=eventNs||waveField.Value is not null||ordinal<=0||Read(absence.SourceEpoch,"Wave.Absence.SourceEpoch")!=Read(cut.SourceEpoch,"ObservationCut.SourceEpoch")||string.IsNullOrEmpty(cut.SourceEpoch.Value)||Int(absence.SourceOrdinal,"Wave.Absence.SourceOrdinal")!=ordinal||Int(absence.KnownThroughOrdinal,"Wave.Absence.KnownThroughOrdinal")!=ordinal||Int(absence.KnownThroughNs,"Wave.Absence.KnownThroughNs")!=eventNs||available<=0||available>Int(cut.KnowledgeCutNs,"ObservationCut.KnowledgeCutNs"))throw new Missing("Wave.ExactCertifiedAbsenceCut");
    Check("RD.NATIVE_WAVE","Complete original native source prefix certifies no target wave through this exact source cut.",new{waveObserved=false,sourceEpoch=absence.SourceEpoch,ordinal,knownThroughNs=eventNs,availableNs=available},new{sourceEpoch=cut.SourceEpoch,sourceOrdinal=ordinal,eventNs});
    return Finish(EsDailyBusinessDecision.NotEligible,"RD.WAVE_NOT_YET_OBSERVED",$"{Scope(s)} no trade. No target wave is observed through source row {ordinal} at {Time(ns)}. Required an observed {(s.Identity.StrategyCode is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade?"Up":"Down")} wave; No Trade.");
   }
   var wave=Wave(s);var bull=s.Identity.StrategyCode is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
   var direction=Read(wave.Direction,"Wave.Direction");Check("RD.NATIVE_WAVE","Target native clock direction, independently of eventual trade direction.",new{direction},new{direction=bull?"Up":"Down"});
   if(direction!=(bull?"Up":"Down"))return Finish(EsDailyBusinessDecision.NotEligible,"RD.WAVE_DIRECTION",$"{Scope(s)} no trade. Captured native wave direction={direction} at {Time(ns)}. Required {(bull?"Up":"Down")}; No Trade.");
   // DC time remains immutable wave context. Entry applicability belongs to the
   // admitted current signal and its target window, never the age/origin of the wave.
   var dc=Read(s.DcIndicators,"DcIndicators");if(!Read(dc.Warm,"DcIndicators.Warm").Value||!Read(dc.Valid,"DcIndicators.Valid").Value)throw new Missing("DcIndicators.UsableCohort");
   var e20=Float(dc.Ema20,"DcIndicators.Ema20");var e50=Float(dc.Ema50,"DcIndicators.Ema50");var e200=Float(dc.Ema200,"DcIndicators.Ema200");
   Check("RD.DC_EMA","Original DC cohort values; no current EMA recapture.",new{ema20=dc.Ema20,ema50=dc.Ema50,ema200=dc.Ema200},new{strictOrder=bull?"EMA20 > EMA50 > EMA200":"EMA20 < EMA50 < EMA200"});
   if(!(bull?e20>e50&&e50>e200:e20<e50&&e50<e200))return Finish(EsDailyBusinessDecision.NotEligible,"RD.DC_EMA_STACK",$"{Scope(s)} no trade. DC EMA state={Ema(e20,e50,e200)} from the bar ending {At(dc.BarEndNs)} (EMA20={N(e20)}, EMA50={N(e50)}, EMA200={N(e200)}). Required {(bull?"Strongly Bullish: EMA20 > EMA50 > EMA200":"Strongly Bearish: EMA20 < EMA50 < EMA200")}; No Trade.");
   return Finish(EsDailyBusinessDecision.Eligible,"RD.ELIGIBLE",$"{Scope(s)} eligible. Signal generated {Time(ns)} is inside [{At(matchedWindow.StartNs)}, {At(matchedWindow.EndNs)}); wave={direction}, DC EMA state={Ema(e20,e50,e200)} from the bar ending {At(dc.BarEndNs)} (20={N(e20)}, 50={N(e50)}, 200={N(e200)}). Required {(bull?"Up and EMA20 > EMA50 > EMA200":"Down and EMA20 < EMA50 < EMA200")}; continue to Market Condition.");
  }catch(Missing missing){var readiness=missing.Path=="DcIndicators.UsableCohort"?$"; captured Warm={s.DcIndicators.Value?.Warm.Value?.Value.ToString()??"unavailable"}, Valid={s.DcIndicators.Value?.Valid.Value?.Value.ToString()??"unavailable"}":"";return Finish(EsDailyBusinessDecision.InputUnavailable,"RD.INPUT_UNAVAILABLE",$"{Scope(s)} strategy error. Required captured input {missing.Path} is unavailable{readiness}. Required present, usable data at this signal's cut; Strategy Error.",missing.Path);}
 }
 public static string? OpportunityKey(EsDailyStrategySnapshot s,EsDailyCanonicalLimits limits)
 {
  try{
   var wave=Wave(s);var dc=Read(wave.Dc,"Wave.Dc");var session=Read(s.InstrumentSession,"InstrumentSession");var epoch=Read(Read(s.ObservationCut,"ObservationCut").SourceEpoch,"ObservationCut.SourceEpoch");
   string[] values=["EsDailyOpportunity.v1",s.Identity.Namespace,s.Identity.EvaluationScopeId,s.Identity.StrategyCode.ToString(),Read(session.Contract,"InstrumentSession.Contract"),Read(session.ValueDate,"InstrumentSession.ValueDate"),epoch,Read(wave.ClockId,"Wave.ClockId"),Read(wave.Direction,"Wave.Direction"),Int(dc.SourceOrdinal,"Wave.Dc.SourceOrdinal").ToString(System.Globalization.CultureInfo.InvariantCulture)];
   return "esdaily.opportunity.v1:"+EsDailyCanonical.Hash(new EsDailyCanonicalValue.List(values.Select(x=>(EsDailyCanonicalValue)new EsDailyCanonicalValue.String(x)).ToImmutableArray()),limits);
  }catch(Missing){return null;}
 }
 public static EsDailyStageAssessment Decision(EsDailyBusinessDecision decision,string code,string explanation,string? missing=null)=>new(decision,code,explanation,[new(code,missing is null?"Performed":"InputUnavailable",explanation,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.String(code),missing is null?[]:[missing])],missing);
 public static EsDailyStageAssessment Unbound(string stage,string capability)=>Decision(EsDailyBusinessDecision.ConfigurationUnavailable,stage+".SNAPSHOT_BINDING_REQUIRED","The actual "+capability+" binding has not been qualified for this snapshot profile.");
}

