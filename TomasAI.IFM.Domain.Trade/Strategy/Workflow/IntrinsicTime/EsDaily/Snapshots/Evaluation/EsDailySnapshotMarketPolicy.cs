using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotRead;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
/// <summary>DailyFuturesGate.v3 availability; final feed suitability is owned here once.</summary>
public sealed class EsDailySnapshotMarketPolicy:IEsDailySnapshotMarketPolicy
{
 public EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot)=>AssessCore(snapshot,null);
 internal EsDailyStageAssessment AssessCore(EsDailyStrategySnapshot snapshot,EsDailyRuntimeBusinessContext? runtime)
 {
  decimal Exact(EsDailyField<EsDailyNumber> f,string path,bool config=false)=>runtime is null?EsDailySnapshotRead.Exact(f,path,config):runtime.Exact(f,path,config);
  long Integer(EsDailyField<EsDailyNumber> f,string path,bool config=false)=>runtime is null?EsDailySnapshotRead.Integer(f,path,config):runtime.Integer(f,path,config);
  long DurationNs(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotRead.DurationNs(f,path):runtime.Duration(f,path);
  EsDailyField<EsDailyNumber> Scalar(EsDailyField<EsDailyPolicyScalars> f,string name)=>runtime is null?EsDailySnapshotRead.Scalar(f,name):runtime.Policies.Scalar(f,name);
  double Float(EsDailyField<EsDailyNumber> f,string path)=>runtime is null?EsDailySnapshotRead.Float(f,path):runtime.Float(f,path);

  var checks=ImmutableArray.CreateBuilder<EsDailyCheck>();
  void Check(string code,string text,EsDailyCanonicalValue actual,EsDailyCanonicalValue required)=>checks.Add(new(code,"Performed",text,actual,required,[]));
  EsDailyStageAssessment Result(EsDailyBusinessDecision decision,string code,string text,string? missing=null)=>new(decision,code,text,checks.ToImmutable(),missing);
  try{
   var config=Need(snapshot.Configuration,"Configuration",true);var market=Need(snapshot.Market,"Market");var cut=Need(snapshot.ObservationCut,"ObservationCut");
   if(Integer(Scalar(config.CoverageLimits,"MarketCalculationPolicyVersion"),"CoverageLimits.MarketCalculationPolicyVersion",true)!=3)throw new Unavailable("DailyFuturesGate.v3",true);
   if(!snapshot.Extensions.TryGetValue("ES.Daily.ResolvedMarketCalculationPolicy.v1",out var declared)||declared is not EsDailyCanonicalValue.Map declaredMap)throw new Unavailable("Configuration.CodeOwnedMarketCalculationProvenance",true);
   var declaration=runtime is null?declaredMap.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal):runtime.Policies.Map(declaredMap);
   bool Declared(string key,string value)=>declaration.TryGetValue(key,out var node)&&node is EsDailyCanonicalValue.String text&&text.Value==value;
   if(!Declared("provenanceKind","CodeOwned")||!Declared("policyId","DailyFuturesGate.v3")||!(runtime is null?Declared("implementationMvid",typeof(DailyFuturesGateCalculator).Assembly.ManifestModule.ModuleVersionId.ToString("D")):declaration.TryGetValue("implementationMvid",out var implementation)&&implementation is EsDailyCanonicalValue.String id&&runtime.Policies.AcceptsImplementation(id.Value))||!Declared("sourceMethod","TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor.IntrinsicTimeStrategyWorkflowRealtimeActor.CreateAssessmentExecute"))throw new Unavailable("Configuration.CodeOwnedMarketCalculationIdentity",true);
   var signal=Integer(cut.SignalCreatedNs,"ObservationCut.SignalCreatedNs");var at=Integer(cut.KnowledgeCutNs,"ObservationCut.KnowledgeCutNs");var skew=DurationNs(config.FutureClockSkew,"Configuration.FutureClockSkew");
   var age=DurationNs(config.SignalMaximumAge,"Configuration.SignalMaximumAge");var created=Integer(cut.OriginalCreatedOnNs,"ObservationCut.OriginalCreatedOnNs");
   var validity=checked(at+DurationNs(Scalar(config.CoverageLimits,"MarketResultLifetimeSeconds"),"CoverageLimits.MarketResultLifetimeSeconds"));validity=Math.Min(validity,Integer(config.EffectiveEndNs,"Configuration.EffectiveEndNs",true));
   Check("MC.SIGNAL_FRESH","Original signal/creation ages use captured policy, with equality at maximum age stale.",Map(("signalNs",I(signal)),("createdNs",I(created)),("captureNs",I(at))),Map(("maximumAgeNs",I(age)),("futureSkewNs",I(skew))));
   if((decimal)signal>at+(decimal)skew||(decimal)at-signal>=age||(decimal)created>at+(decimal)skew||(decimal)at-created>=age)throw new Unavailable("MC.SIGNAL_STALE");
   void Fresh(EsDailyField<EsDailySourceReceipt> field,long maximumAge,string name,bool eventTime){
    var r=Need(field,name+".Receipt");var observed=Integer(eventTime?r.EventNs:r.ObservedNs,name+".ObservedNs");var available=Integer(r.AvailableNs,name+".ActualAvailableNs");var sequence=Integer(r.SourceOrdinal,name+".Sequence");
    Check(name+".FRESH","Original source receipt must be available at capture and within published age/skew.",Map(("observedNs",I(observed)),("availableNs",I(available)),("sequence",I(sequence))),Map(("captureNs",I(at)),("ageExclusiveNs",I(maximumAge)),("skewNs",I(skew))));
    if(available>at||!DailyFuturesMarketMath.MetadataTrustworthy(observed,available,at,skew,sequence)||(decimal)at-observed>=maximumAge)throw new Unavailable(name+".FreshTrustworthyReceipt");
    validity=Math.Min(validity,checked(observed+maximumAge));
   }
   Fresh(market.QuoteReceipt,DurationNs(config.QuoteMaximumAge,"Configuration.QuoteMaximumAge"),"MC.QUOTE",true);
   Fresh(market.TradeReceipt,DurationNs(config.LastTradeMaximumAge,"Configuration.LastTradeMaximumAge"),"MC.TRADE",true);
   Fresh(market.FeedReceipt,DurationNs(config.FeedStatusMaximumAge,"Configuration.FeedStatusMaximumAge"),"MC.FEED",false);
   var healthy=Need(market.FeedHealthy,"Market.FeedHealthy").Value;
   Check("MC.FEED_SUITABILITY","Legacy v3 available/unusable feed evidence now has its final new-exposure check once in Market.",new EsDailyCanonicalValue.Boolean(healthy),new EsDailyCanonicalValue.Boolean(true));
   if(!DailyFuturesMarketMath.DataQualityUsable(true,true,!healthy))return Result(EsDailyBusinessDecision.NotEligible,"MC.FEED_UNHEALTHY","ES feed explicitly reports unhealthy. Retains the legacy final new-exposure restriction in Market; Selection does not check it again.");
   var bid=Exact(market.Bid,"Market.Bid");var ask=Exact(market.Ask,"Market.Ask");var instrument=Need(snapshot.InstrumentSession,"InstrumentSession");var tick=Exact(instrument.TickSize,"InstrumentSession.TickSize");
   if(tick<=0)throw new Unavailable("InstrumentSession.PositiveTickSize");
   Check("MC.QUOTE_GEOMETRY","Original v3 quote validation: positive, ordered, on grid. Spread width/depth are not Market vetoes.",Map(("bid",D(bid)),("ask",D(ask)),("spreadTicks",D((ask-bid)/tick))),Map(("tick",D(tick)),("rule",S("PositiveOrderedOnGrid.NoWidthOrDepthVeto.v3"))));
   if(!DailyFuturesMarketMath.QuoteValid(bid,ask,tick))throw new Unavailable("MC.QUOTE_INVALID");
   if(Exact(market.LastTrade,"Market.LastTrade")<=0)throw new Unavailable("MC.TRADE_POSITIVE_VALUE");
   var sessionAge=DurationNs(Scalar(config.CoverageLimits,"SessionCalendarMaximumAgeSeconds"),"CoverageLimits.SessionCalendarMaximumAgeSeconds");
   var eventAge=DurationNs(Scalar(config.CoverageLimits,"EventRiskCalendarMaximumAgeSeconds"),"CoverageLimits.EventRiskCalendarMaximumAgeSeconds");
   Fresh(snapshot.InstrumentSession.SourceReceipt is {} sessionReceipt?EsDailyField<EsDailySourceReceipt>.Present(sessionReceipt):new(),sessionAge,"MC.SESSION",false);
   _=Need(instrument.IsTradingSession,"InstrumentSession.IsTradingSession"); // Closed calendar data is available; Regime owns applicability.
   Fresh(market.EventCoverageReceipt,eventAge,"MC.CALENDAR",false);
   var coverage=Need(market.EventCoverageReceipt,"Market.EventCoverageReceipt");var policy=Need(config.CalendarCoveragePolicy,"Configuration.CalendarCoveragePolicy",true);
   if(Need(coverage.SourceVersion,"CalendarCoverage.PolicyVersion")!=policy)throw new Unavailable("MC.CALENDAR_POLICY_MISMATCH");
   var start=Integer(market.EventCoverageStartNs,"Market.EventCoverageStartNs");var end=Integer(market.EventCoverageEndNs,"Market.EventCoverageEndNs");
   if(start>signal||end<=at)throw new Unavailable("MC.CALENDAR_COVERAGE_UNAVAILABLE");
   validity=Math.Min(validity,end);
   var events=Need(market.EconomicEvents,"Market.EconomicEvents");
   Check("MC.CALENDAR_AVAILABLE","Versioned captured coverage includes the cut. Elevated events remain evidence, not a v3 blackout veto.",Map(("startNs",I(start)),("endNs",I(end)),("eventCount",I(events.Items.Length))),Map(("policyVersion",S(policy)),("captureNs",I(at)),("blackoutVeto",new EsDailyCanonicalValue.Boolean(false))));
   if(Need(config.CompletedCohortPolicy,"Configuration.CompletedCohortPolicy",true)!=EsDailyCompletedCohortPolicy.Version)throw new Unavailable("Configuration.CompletedCohortPolicy.SupportedVersion",true);
   var indicators=Need(market.CurrentIndicators,"Market.CurrentIndicators");
   if(!Need(indicators.Warm,"CurrentIndicators.Warm").Value||!Need(indicators.Valid,"CurrentIndicators.Valid").Value||Float(indicators.Atr14,"CurrentIndicators.Atr14")<=0)throw new Unavailable("MC.ATR_NOT_READY");
   var bar=Integer(indicators.BarEndNs,"CurrentIndicators.BarEndNs");var published=Integer(indicators.PublishedNs,"CurrentIndicators.PublishedNs");var available=Integer(indicators.AvailableNs,"CurrentIndicators.AvailableNs");
   long? calculated=indicators.AtrReceipt.Value?.CalculatedNs is {Status:EsDailyFieldStatus.Present} calc?Integer(calc,"CurrentIndicators.AtrReceipt.CalculatedNs"):null;
   var cohort=EsDailyCompletedCohortPolicy.Assess(signal,at,bar,published,available,skew,calculated);
   Check("MC.ATR_COHORT","Named completed-five-minute policy uses truthful timestamps/skew; no DC EMA or strategy ATR>=10 comparison occurs here.",Map(("barEndNs",I(bar)),("publishedNs",I(published)),("availableNs",I(available))),Map(("policy",S(EsDailyCompletedCohortPolicy.Version)),("expectedBarEndNs",I(cohort.ExpectedBarEndNs)),("skewNs",I(skew))));
   if(!cohort.Usable)throw new Unavailable("MC."+cohort.Reason);
   validity=Math.Min(validity,checked(bar+EsDailyCompletedCohortPolicy.IntervalNs+30_000_000_000L));
   if(runtime is null)checks.Add(EsDailyOperatorValidityCodec.Check(validity,"DailyFuturesGate.v3 captured published result lifetime, source expiries, calendar coverage and current ATR cohort; original source-domain cut"));else{runtime.AddCheck(EsDailyOperatorValidityCodec.CheckCode,"Performed","Actual operator validity derived from captured published lifetime/source/effectivity bounds.",new EsDailyRuntimeValidity(validity,"DailyFuturesGate.v3 captured published result lifetime, source expiries, calendar coverage and current ATR cohort; original source-domain cut"),null,[]);checks.Add(new(EsDailyOperatorValidityCodec.CheckCode,"Performed","DailyFuturesGate.v3 captured published result lifetime, source expiries, calendar coverage and current ATR cohort; original source-domain cut",new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.Null(),[]));}
   return Result(EsDailyBusinessDecision.Eligible,"MC.AVAILABLE","DailyFuturesGate.v3: captured market/feed/session/calendar/current ATR evidence is suitable; no DC EMA, guard, pressure, depth/spread-width or blackout strategy decision ran here.");
  }catch(Unavailable missing){checks.Add(new("MC.MISSING","InputUnavailable",missing.Message,new EsDailyCanonicalValue.Null(),S(missing.Path),[missing.Path]));return Result(missing.Configuration?EsDailyBusinessDecision.ConfigurationUnavailable:EsDailyBusinessDecision.InputUnavailable,missing.Configuration?"MC.CONFIGURATION_UNAVAILABLE":"MC.INPUT_UNAVAILABLE",missing.Message,missing.Path);}
 }
 internal static EsDailyCanonicalValue.Map Map(params (string Name,EsDailyCanonicalValue Value)[] entries)=>new(entries.Select(x=>KeyValuePair.Create(x.Name,x.Value)).ToImmutableArray());
 internal static EsDailyCanonicalValue.String S(string s)=>new(s);
 internal static EsDailyCanonicalValue.Integer I(long n)=>new(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
 internal static EsDailyCanonicalValue.Decimal D(decimal n)=>new(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

