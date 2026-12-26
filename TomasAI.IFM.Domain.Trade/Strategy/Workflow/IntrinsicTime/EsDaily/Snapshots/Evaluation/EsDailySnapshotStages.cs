using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

public sealed record EsDailyStageAssessment(EsDailyBusinessDecision Decision,string ReasonCode,string Explanation,ImmutableArray<EsDailyCheck> Checks,string? MissingField=null);
public interface IEsDailySnapshotMarketPolicy { EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot); }
public interface IEsDailySnapshotSelectionBinding { ValueTask<EsDailyOperatorResult> ResolveAsync(EsDailyStrategySnapshot snapshot,EsDailyEconomicAssessment? assessment,ImmutableArray<EsDailyOperatorResult> priorResults,CancellationToken cancellationToken); }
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
  EsDailyStageAssessment Finish(EsDailyBusinessDecision decision,string code,string explanation,string? missing=null){var result=Decision(decision,code,explanation,missing);var evaluated=checks.ToImmutable();foreach(var rule in new[]{"RD.ORIGINAL_SIGNAL_WINDOW","RD.ENABLED","RD.NATIVE_WAVE","RD.DC_RTH","RD.DC_EMA"})if(!evaluated.Any(c=>c.RuleCode==rule))evaluated=evaluated.Add(new(rule,"NotPerformed","Not evaluated after "+code+": "+explanation,new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.String(rule),[]));return result with{Checks=evaluated.AddRange(result.Checks)};}
  try{
   var session=Read(s.InstrumentSession,"InstrumentSession");
   var trading=Read(session.IsTradingSession,"InstrumentSession.IsTradingSession").Value;Check("RD.SESSION","Captured calendar session applicability.",new{isTradingSession=trading},new{isTradingSession=true});
   if(!trading)return Finish(EsDailyBusinessDecision.NotApplicable,"RD.SESSION_CLOSED","The authoritative captured session is closed.");
   var ns=Int(Read(s.ObservationCut,"ObservationCut").SignalCreatedNs,"ObservationCut.SignalCreatedNs");var target=s.Identity.StrategyCode.ToString();
   var windows=Read(session.Windows,"InstrumentSession.Windows").Items.Where(w=>Read(w.WindowId,"Window.WindowId")==target||Read(w.WindowId,"Window.WindowId").StartsWith(target+".",StringComparison.Ordinal)).ToArray();
   if(windows.Length==0)throw new Missing("InstrumentSession.Windows.ForTarget");
   Check("RD.ORIGINAL_SIGNAL_WINDOW","Original signal creation, never receiver time, determines the target horizon.",new{signalCreatedNs=ns},new{windows=windows.Select(w=>new{id=w.WindowId.Value,startInclusiveNs=Int(w.StartNs,"Window.StartNs"),endExclusiveNs=Int(w.EndNs,"Window.EndNs")}).ToArray()});
   if(!windows.Any(w=>ns>=Int(w.StartNs,"Window.StartNs")&&ns<Int(w.EndNs,"Window.EndNs")))return Finish(EsDailyBusinessDecision.NotApplicable,"RD.OUTSIDE_ENTRY_WINDOW","Original signal creation is outside the target start-inclusive/end-exclusive windows.");
   if(s.Configuration.Status!=EsDailyFieldStatus.Present||s.Configuration.Value?.Enabled.Status!=EsDailyFieldStatus.Present)return Finish(EsDailyBusinessDecision.ConfigurationUnavailable,"RD.ENABLED_UNAVAILABLE","The resolved target enabled state is missing.");
   var enabled=Read(s.Configuration.Value.Enabled,"Configuration.Enabled").Value;Check("RD.ENABLED","Captured target enablement.",new{enabled},new{enabled=true});
   if(!enabled)return Finish(EsDailyBusinessDecision.NotApplicable,"RD.TARGET_DISABLED","The resolved target is explicitly disabled.");
   var waveField=s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>Read(s.MorningBull,"MorningBull").Wave,EsDailyStrategyCode.MorningBear=>Read(s.MorningBear,"MorningBear").Wave,EsDailyStrategyCode.AfternoonBullFade=>Read(s.AfternoonBullFade,"AfternoonBullFade").Wave,_=>Read(s.AfternoonBearExtension,"AfternoonBearExtension").Wave};
   if(waveField.Status==EsDailyFieldStatus.NotObserved){
    var absence=waveField.KnownThroughWatermark??throw new Missing("Wave.CertifiedAbsenceWatermark");var cut=Read(s.ObservationCut,"ObservationCut");
    var ordinal=Int(cut.SourceOrdinal,"ObservationCut.SourceOrdinal");var eventNs=Int(cut.ExchangeEventNs,"ObservationCut.ExchangeEventNs");var available=Int(absence.AvailableNs,"Wave.Absence.AvailableNs");
    if(Read(absence.SourceId,"Wave.Absence.SourceId")!="ES.Daily.CertifiedNativeWaveAbsence.v1"||Read(absence.SourceVersion,"Wave.Absence.SourceVersion")!="ES.Daily.CertifiedNativeWaveAbsence.v1"||Int(absence.EventNs,"Wave.Absence.EventNs")!=eventNs||waveField.Value is not null||ordinal<=0||Read(absence.SourceEpoch,"Wave.Absence.SourceEpoch")!=Read(cut.SourceEpoch,"ObservationCut.SourceEpoch")||string.IsNullOrEmpty(cut.SourceEpoch.Value)||Int(absence.SourceOrdinal,"Wave.Absence.SourceOrdinal")!=ordinal||Int(absence.KnownThroughOrdinal,"Wave.Absence.KnownThroughOrdinal")!=ordinal||Int(absence.KnownThroughNs,"Wave.Absence.KnownThroughNs")!=eventNs||available<=0||available>Int(cut.KnowledgeCutNs,"ObservationCut.KnowledgeCutNs"))throw new Missing("Wave.ExactCertifiedAbsenceCut");
    Check("RD.NATIVE_WAVE","Complete original native source prefix certifies no target wave through this exact source cut.",new{waveObserved=false,sourceEpoch=absence.SourceEpoch,ordinal,knownThroughNs=eventNs,availableNs=available},new{sourceEpoch=cut.SourceEpoch,sourceOrdinal=ordinal,eventNs});
    return Finish(EsDailyBusinessDecision.NotEligible,"RD.WAVE_NOT_YET_OBSERVED","The complete captured native prefix has not observed a target wave; this is an explained No Trade.");
   }
   var wave=Wave(s);var bull=s.Identity.StrategyCode is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
   var direction=Read(wave.Direction,"Wave.Direction");Check("RD.NATIVE_WAVE","Target native clock direction, independently of eventual trade direction.",new{direction},new{direction=bull?"Up":"Down"});
   if(direction!=(bull?"Up":"Down"))return Finish(EsDailyBusinessDecision.NotEligible,"RD.WAVE_DIRECTION","Native wave direction is unsuitable for this target.");
   var rth=Read(wave.DcInRth,"Wave.DcInRth").Value;Check("RD.DC_RTH","Native DC must belong to regular trading hours.",new{dcInRth=rth},new{dcInRth=true});
   if(!rth)return Finish(EsDailyBusinessDecision.NotEligible,"RD.DC_OUTSIDE_RTH","The native DC occurred outside RTH.");
   var dc=Read(s.DcIndicators,"DcIndicators");if(!Read(dc.Warm,"DcIndicators.Warm").Value||!Read(dc.Valid,"DcIndicators.Valid").Value)throw new Missing("DcIndicators.UsableCohort");
   var e20=Float(dc.Ema20,"DcIndicators.Ema20");var e50=Float(dc.Ema50,"DcIndicators.Ema50");var e200=Float(dc.Ema200,"DcIndicators.Ema200");
   Check("RD.DC_EMA","Original DC cohort values; no current EMA recapture.",new{ema20=dc.Ema20,ema50=dc.Ema50,ema200=dc.Ema200},new{strictOrder=bull?"EMA20 > EMA50 > EMA200":"EMA20 < EMA50 < EMA200"});
   if(!(bull?e20>e50&&e50>e200:e20<e50&&e50<e200))return Finish(EsDailyBusinessDecision.NotEligible,"RD.DC_EMA_STACK","Original DC EMA20/50/200 ordering does not match the target.");
   return Finish(EsDailyBusinessDecision.Eligible,"RD.ELIGIBLE","Original signal time/window, native RTH DC and DC EMA ordering qualify this target.");
  }catch(Missing missing){return Finish(EsDailyBusinessDecision.InputUnavailable,"RD.INPUT_UNAVAILABLE",missing.Message,missing.Path);}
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

