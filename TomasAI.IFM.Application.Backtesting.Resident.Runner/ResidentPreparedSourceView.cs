using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using static TomasAI.IFM.Application.Backtesting.Resident.Runner.BacktestingPreparedWorkflowRunner;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
/// <summary>Saved facts projected at the current cut; no copied wave, selection, financial authority or case identity.</summary>
internal sealed class ResidentPreparedSourceView:IEsDailySnapshotSourceViewReader
{
 readonly BacktestingPreparedSessionPayload data;readonly HistoricalNativeSnapshotAdapter native;readonly ImmutableArray<string> selected;readonly EsDailySnapshotMarketMemory markets=new(64);
 readonly BacktestingPreparedInstrument instrument;
 readonly BacktestingPreparedReplayRecord initialRow;
 readonly Dictionary<long,EsDailyIndicatorFacts> indicatorCohorts=[];
 readonly ImmutableArray<EsDailyIndicatorFacts> currentCohorts;
 int currentCohortIndex=-1;
 readonly Dictionary<long,List<BacktestingPreparedFeedPublication>> feeds=[];
 readonly Dictionary<EsDailyStrategyCode,BacktestingPreparedStrategyTemplate> templates=[];
 readonly Dictionary<EsDailyStrategyCode,ImmutableDictionary<string,EsDailyCanonicalValue>> declarations=[];
 readonly Dictionary<EsDailyStrategyCode,EsDailyField<EsDailyH2Manifest>> histories=[];
 readonly EsDailyField<EsDailyWindowRoster> windows;
 BacktestingPreparedReplayRecord? instrumentRow;EsDailyField<EsDailyInstrumentSession>? instrumentFacts;
 public ResidentPreparedSourceView(BacktestingPreparedResidentContext prepared,HistoricalNativeSnapshotAdapter native,ImmutableArray<string> selected):this(prepared,native,selected,null){}
 public ResidentPreparedSourceView(BacktestingPreparedResidentContext prepared,HistoricalNativeSnapshotAdapter native,ImmutableArray<string> selected,BacktestingPreparedReplayRecord? firstRow)
 {
  data=prepared.Payload;this.native=native;this.selected=selected;instrument=data.Instruments.Single(x=>x.Root=="ES");
  initialRow=firstRow??data.ReplayRecords[0];
  if(data.CausalSource is{} causal){foreach(var f in causal.Cohorts)if(f.Value is{} value)indicatorCohorts.Add(MaybeLong(value.PublishedNs),value);}
  else if(data.InitialSeed.DcIndicators?.Value is{} seed)indicatorCohorts.Add(MaybeLong(seed.PublishedNs),seed);
  currentCohorts=indicatorCohorts.Values.OrderBy(f=>MaybeLong(f.AvailableNs)).ToImmutableArray();
  foreach(var f in data.FeedPublications){if(!feeds.TryGetValue(f.RawOrdinal,out var bucket))feeds[f.RawOrdinal]=bucket=[];bucket.Add(f);}
  foreach(var t in data.StrategyTemplates){var code=Enum.Parse<EsDailyStrategyCode>(t.Strategy);templates.Add(code,t);declarations.Add(code,Declarations(t.PolicyDeclarations!));histories.Add(code,Clock(t.H2));}
  windows=EsDailyField<EsDailyWindowRoster>.Present(new(){Items=data.StrategyBindings.Select(b=>new EsDailyWindow{WindowId=Text(b.Strategy),StartNs=N(b.WindowStartNs),EndNs=N(b.WindowEndNs)}).ToImmutableArray()});
 }
 public ResidentPreparedSourceView(ResidentPreparedSourceView preparedView,HistoricalNativeSnapshotAdapter native,ImmutableArray<string> selected)
 {
  data=preparedView.data;this.native=native;this.selected=selected;instrument=preparedView.instrument;
  initialRow=preparedView.initialRow;indicatorCohorts=preparedView.indicatorCohorts;currentCohorts=preparedView.currentCohorts;
  feeds=preparedView.feeds;templates=preparedView.templates;declarations=preparedView.declarations;histories=preparedView.histories;windows=preparedView.windows;
 }
 BacktestingPreparedReplayRecord current=null!;EsDailyNativeMilestoneObservation? milestone;
 public void Set(BacktestingPreparedReplayRecord row,EsDailyNativeMilestoneObservation? price){current=row;milestone=price;}
 public ImmutableArray<EsDailyStrategySnapshot> PreparedFacts()
 {
  var result=ImmutableArray.CreateBuilder<EsDailyStrategySnapshot>(4);
  foreach(var code in Enum.GetValues<EsDailyStrategyCode>())
  {
   var t=templates[code];var config=t.Configuration;
   if(!selected.Contains(t.Strategy)&&config.Value is{} value)config=config with{Value=value with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false))}};
   result.Add(new(){Identity=new(new("EsDailyStrategySnapshot"),"ResidentPrepared","Prepared",Guid.Empty,"","","",code,"Daily","Prepared.Binding.v1"),
    Configuration=config,Catalog=t.Catalog,InstrumentSession=InstrumentAt(initialRow),Market=t.MarketTemplate??new(),Extensions=declarations[code],
    MorningBull=EsDailyField<EsDailyMorningBullPayload>.Present(new(){Guard=t.Guard,History=histories[code],Protection=t.Protection}),
    MorningBear=EsDailyField<EsDailyMorningBearPayload>.Present(new(){Protection=t.Protection}),
    AfternoonBullFade=EsDailyField<EsDailyAfternoonBullFadePayload>.Present(new(){History=histories[code],Protection=t.Protection}),
    AfternoonBearExtension=EsDailyField<EsDailyAfternoonBearExtensionPayload>.Present(new(){History=histories[code],Protection=t.Protection})});
  }
  return result.MoveToImmutable();
 }
 public EsDailyIndicatorFacts DcIndicatorsAt(long available)=>data.InitialSeed.DcIndicators is{Status:EsDailyFieldStatus.Present,Value:{} dc}&&Present(dc.AvailableNs)&&Long(dc.AvailableNs)<=available?dc:new();
 BacktestingPreparedFeedPublication? Feed(BacktestingPreparedReplayRecord row)
 {if(feeds.TryGetValue(row.Ordinal,out var bucket))foreach(var f in bucket)if(f.AvailableNs<=row.AvailableNs)return f;
  if(data.PreparedReadinessModel is{} model&&row.EventNs>=model.CoverageStartNs&&row.EventNs<model.CoverageEndNs)return new(row.Ordinal,row.AvailableNs,row.AvailableNs,row.OriginalSequence,true,model.ModelId);
  return null;}
 public EsDailyField<EsDailyInstrumentSession> InstrumentAt(BacktestingPreparedReplayRecord row)
 {
  if(ReferenceEquals(instrumentRow,row)&&instrumentFacts is not null)return instrumentFacts;
  var i=instrument;var c=data.Calendar;var f=Feed(row);
  var value=new EsDailyInstrumentSession{Contract=Text(i.Contract),ValueDate=Text(data.SessionDate.ToString("yyyy-MM-dd")),CalendarId=c.CalendarId??new(),CalendarVersion=c.CalendarVersion??new(),ExchangeTimezone=Text(c.TimeZone),RthStartNs=N(c.SessionOpenNs),RthEndNs=N(c.SessionCloseNs),FlattenNs=c.FlattenNs??new(),IsTradingSession=c.IsTradingSession??new(),IsHoliday=c.IsHoliday??new(),IsShortened=EsDailyField<EsDailyFlag>.Present(new(c.IsShortSession)),TickSize=EsDailyField<EsDailyNumber>.Present(i.TickSize),Multiplier=EsDailyField<EsDailyNumber>.Present(i.PointValue),Currency=i.Currency??new(),Windows=windows};
  instrumentRow=row;return instrumentFacts=EsDailyField<EsDailyInstrumentSession>.Present(value,f is null?null:Receipt(f,SourceId("DeclaredFixedSessionCalendar"),c.CalendarVersion?.Value??"Unavailable"));
 }
 public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)
 =>ReadCore(trigger,false);
 public EsDailySnapshotSourceView? ReadRuntime(EsDailySnapshotCaptureTrigger trigger)
 =>ReadCore(trigger,true);
 public EsDailySnapshotSourceView? ReadRuntime(EsDailySnapshotCaptureTrigger trigger,EsDailyFactOnlyNativePublication? actualNative,bool mappedFinancialCut)
 =>ReadCore(trigger,true,actualNative,mappedFinancialCut);
 public EsDailySnapshotSourceView ReadUnavailableNativeRuntime(EsDailySnapshotCaptureTrigger trigger,string reason)
 {
  var targets=PreparedFacts().ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>s with{
   DcIndicators=new(){Reason=reason},FinancialObservation=new(){Reason="Actual financial origin is unavailable."},
   MorningBull=s.MorningBull.Value is{} bull?s.MorningBull with{Value=bull with{Wave=new(){Reason=reason}}}:s.MorningBull,
   MorningBear=s.MorningBear.Value is{} bear?s.MorningBear with{Value=bear with{Wave=new(){Reason=reason}}}:s.MorningBear,
   AfternoonBullFade=s.AfternoonBullFade.Value is{} fade?s.AfternoonBullFade with{Value=fade with{Wave=new(){Reason=reason}}}:s.AfternoonBullFade,
   AfternoonBearExtension=s.AfternoonBearExtension.Value is{} extension?s.AfternoonBearExtension with{Value=extension with{Wave=new(){Reason=reason}}}:s.AfternoonBearExtension,
   Extensions=s.Extensions.SetItem("Resident.PreparedSourceQualification.v1",SourceQualification(false))});
  return new(trigger.SourceEpoch!,trigger.SourceOrdinal!.Value,current.AvailableNs,targets);
 }
 EsDailySnapshotSourceView? ReadCore(EsDailySnapshotCaptureTrigger trigger,bool runtime,EsDailyFactOnlyNativePublication? actualNative=null,bool mappedFinancialCut=false)
 {
  var mapped=mappedFinancialCut&&trigger.KnowledgeCutNs is{} k&&k>=current.AvailableNs&&k-current.AvailableNs<=99;
  if(trigger.EventNs!=current.EventNs||trigger.KnowledgeCutNs!=current.AvailableNs&&!mapped)throw new InvalidOperationException("BACKTEST.RESIDENT.EXACT_SOURCE_CUT_REQUIRED");
  var update=native.CurrentSourceUpdate;var sourceFacts=actualNative?.Facts??update.Facts;var prefix=actualNative?.OriginalPrefixComplete??update.OriginalPrefixComplete;
  var facts=(runtime?EsDailyRetainedFactsSnapshotAdapter.TryCreateRuntimeFacts(sourceFacts,trigger):EsDailyRetainedFactsSnapshotAdapter.TryCreate(sourceFacts,trigger,Limits))??throw new InvalidOperationException("BACKTEST.RESIDENT.CURRENT_FACTS_REQUIRED");facts=EsDailySnapshotWaveAbsencePublication.Apply(facts,sourceFacts,prefix,trigger);
  var publication=actualNative??new EsDailyFactOnlyNativePublication(sourceFacts,instrument.Contract,data.SessionDate,current.OriginalRowSha256!,null,null,"ResidentPrepared.TypedSource.v1",current.Provenance.SourceSha256,prefix,PressureFacts:update.PriceVolume is{} pv?EsDailyPriceVolume.Measure(pv,current.EventNs):null);
  var targets=facts.Targets.ToImmutableDictionary(pair=>pair.Key,pair=>
  {
   var s=pair.Value;var t=templates[s.Identity.StrategyCode];var config=t.Configuration;
   if(!selected.Contains(t.Strategy)&&config.Value is{} v)config=config with{Value=v with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false),new(){SourceId=Text("Resident.RunSelection"),AvailableNs=N(current.AvailableNs)})}};
   var result=s with{InstrumentSession=InstrumentAt(current),Configuration=config,Catalog=t.Catalog,FinancialObservation=new(),PriorContext=EsDailyField<EsDailyPriorContext>.Present(new(){KnownConsumed=EsDailyField<EsDailyFlag>.Present(new(false)),Predecessors=EsDailyField<EsDailyResultReferences>.Present(new())}),Market=Market(t),Provenance=EsDailyField<EsDailyProvenance>.Present(new(){Classification=Text(data.Classification.ToString()),SourceModelId=Text("Prepared.TypedResident.v1"),SourceModelVersion=Text("1"),DerivationId=Text(current.Provenance.SourceSha256)}),Extensions=declarations[s.Identity.StrategyCode].SetItem("Resident.PreparedSourceQualification.v1",SourceQualification(prefix,actualNative is not null))};
   // Same prepared-indicator metadata attachment as IMWaveRunner: numeric DC values stay native-derived.
   if(result.DcIndicators.Value is{} actual&&indicatorCohorts.TryGetValue(MaybeLong(actual.PublishedNs),out var declared)&&MaybeLong(declared.AvailableNs)<=current.AvailableNs)
    result=result with{DcIndicators=result.DcIndicators with{Value=actual with{Ema20=Present(declared.Ema20)?actual.Ema20:declared.Ema20,Ema50=Present(declared.Ema50)?actual.Ema50:declared.Ema50,Ema200=Present(declared.Ema200)?actual.Ema200:declared.Ema200,Atr14=Present(declared.Atr14)?actual.Atr14:declared.Atr14,Warm=declared.Warm,Valid=declared.Valid,CohortId=declared.CohortId,AvailableNs=declared.AvailableNs,EmaReceipt=declared.EmaReceipt,AtrReceipt=declared.AtrReceipt,CompletionPolicyId=declared.CompletionPolicyId}}};
   if(result.MorningBull.Value is{} b)result=result with{MorningBull=result.MorningBull with{Value=b with{Guard=t.Guard,History=histories[s.Identity.StrategyCode],Pressure=EsDailySnapshotPressurePublication.Create(publication,sourceFacts.BullWave?.Direction)}}};
   if(result.AfternoonBullFade.Value is{} a)result=result with{AfternoonBullFade=result.AfternoonBullFade with{Value=a with{History=histories[s.Identity.StrategyCode],Pressure=EsDailySnapshotPressurePublication.Create(publication,sourceFacts.BullWave?.Direction)}}};
   if(result.AfternoonBearExtension.Value is{} e)result=result with{AfternoonBearExtension=result.AfternoonBearExtension with{Value=e with{History=histories[s.Identity.StrategyCode],Pressure=EsDailySnapshotPressurePublication.Create(publication,sourceFacts.BearWave?.Direction)}}};
   if(!runtime&&milestone is not null)result=EsDailyNativeMilestonePublication.Attach(result,milestone);return result;
  });return new(trigger.SourceEpoch!,trigger.SourceOrdinal!.Value,current.AvailableNs,targets);
 }
 internal EsDailySnapshotAuxiliaryPublication ReadMarketAuxiliary(EsDailySnapshotCaptureTrigger trigger,BacktestingPreparedReplayRecord row)
 {
  if(trigger.EventNs!=row.EventNs||trigger.SourceOrdinal!=row.OriginalSequence||trigger.KnowledgeCutNs is not{} cut||row.AvailableNs>cut||cut-row.AvailableNs>99)
   throw new InvalidOperationException("BACKTEST.RESIDENT.EXACT_MARKET_CUT_REQUIRED");
  Set(row,null);var session=InstrumentAt(row);
  return new(trigger.Namespace,trigger.EvaluationScopeId,instrument.Contract,data.SessionDate.ToString("yyyy-MM-dd"),
   SourceId("ResidentCausalMarketProjection"),row.AvailableNs,row.EventNs,
   templates.ToImmutableDictionary(p=>p.Key,p=>new EsDailySnapshotAuxiliaryTarget{InstrumentSession=session,Market=Market(p.Value)}));
 }
 EsDailyField<EsDailyMarketFacts> Market(BacktestingPreparedStrategyTemplate template)
 {
  if(data.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation)
  {
   // A recorded trade supplies trade facts only. Missing health/book/calendar-event/VX inputs stay missing.
   var basis=template.MarketTemplate!.Value??new EsDailyMarketFacts();
   var receipt=new EsDailySourceReceipt{SourceId=Text(SourceId("OriginalTrade")),SourceVersion=Text(current.Provenance.ProducerVersion),SourceOrdinal=N(current.OriginalSequence),EventNs=N(current.EventNs),ObservedNs=N(current.ReceiveNs),AvailableNs=N(current.AvailableNs),PayloadSha256=Text(current.OriginalRowSha256!),LineageSha256=Text(current.Provenance.SourceSha256),ClockDomain=Text("UTC")};
   var value=basis with{LastTrade=current.TradePrice is{} price?EsDailyField<EsDailyNumber>.Present(price,receipt):new(),LastTradeSize=current.TradeQuantity is{} size?EsDailyField<EsDailyNumber>.Present(N(size,"contracts").Value!,receipt):new(),TradeReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};
   if(current.QuoteChannelBound){
    var q=current.QuoteObservation;var provenance=data.QuoteSource!.Provenance;
    var qr=q is null?null:new EsDailySourceReceipt{SourceId=Text(provenance.SourceId),SourceVersion=Text(provenance.ProducerVersion),SourceEpoch=Text(Feed(current)?.Generation??basis.FeedGeneration.Value??""),SourceOrdinal=N(q.OriginalOrdinal),EventNs=N(q.EventNs),ObservedNs=N(q.ReceiveNs),AvailableNs=N(q.AvailableNs),PayloadSha256=Text(provenance.SourceSha256),ClockDomain=Text("UTC")};
    EsDailyField<EsDailyNumber> Price(decimal? p)=>p is{} v?EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points",provenance.ProducerVersion,ExactText:v.ToString(System.Globalization.CultureInfo.InvariantCulture)),qr):new(){Reason="No available original quote at this source cut."};
    value=value with{Bid=Price(q?.Bid),Ask=Price(q?.Ask),BidSize=q is null?new():N(q.BidQuantity,"contracts"),AskSize=q is null?new():N(q.AskQuantity,"contracts"),Spread=Price(q?.Ask-q?.Bid),QuoteReceipt=qr is null?new():EsDailyField<EsDailySourceReceipt>.Present(qr)};
   }
   while(currentCohortIndex+1<currentCohorts.Length&&MaybeLong(currentCohorts[currentCohortIndex+1].AvailableNs)<=current.EventNs)currentCohortIndex++;
   if(currentCohortIndex>=0)value=value with{CurrentIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(currentCohorts[currentCohortIndex])};
   var feed=Feed(current);if(feed is not null)value=value with{FeedGeneration=Text(feed.Generation),FeedHealthy=EsDailyField<EsDailyFlag>.Present(new(feed.Healthy)),FeedReceipt=EsDailyField<EsDailySourceReceipt>.Present(Receipt(feed,SourceId("DeclaredPreparedArchiveReadiness"),data.PreparedReadinessModel?.ModelId??"VerifiedArchiveSource.v1"))};
   if(feed is not null&&data.PreparedReadinessModel is{} declared)value=value with{EventCoverageStartNs=N(declared.CoverageStartNs),EventCoverageEndNs=N(declared.CoverageEndNs),EventCoverageReceipt=EsDailyField<EsDailySourceReceipt>.Present(Receipt(feed,declared.EconomicCoverageMeaning,template.Configuration.Value?.CalendarCoveragePolicy.Value??"Unavailable"))};
   return EsDailyField<EsDailyMarketFacts>.Present(value);
  }
  var prior=template.MarketTemplate!;if(prior.Value is not{} v)return prior;var i=instrument;var f=Feed(current);var generation=f?.Generation??v.FeedGeneration.Value;if(generation is null)return new(){Reason="Saved feed generation unavailable."};
  var bid=current.Bids.FirstOrDefault();var ask=current.Asks.FirstOrDefault();if(bid is null||ask is null)return prior with{Value=v with{Bid=new(),Ask=new(),BidSize=new(),AskSize=new(),Spread=new(),QuoteReceipt=new(),LastTrade=current.TradePrice is{} price?EsDailyField<EsDailyNumber>.Present(price):new(),LastTradeSize=current.TradeQuantity is{} size?N(size,"contracts"):new(),TradeReceipt=EsDailyField<EsDailySourceReceipt>.Present(new(){SourceId=Text(SourceId("OriginalTrade")),SourceVersion=Text(current.Provenance.ProducerVersion),SourceOrdinal=N(current.OriginalSequence),EventNs=N(current.EventNs),ObservedNs=N(current.ReceiveNs),AvailableNs=N(current.AvailableNs),PayloadSha256=Text(current.OriginalRowSha256!),LineageSha256=Text(current.Provenance.SourceSha256),ClockDomain=Text("UTC")}),FeedGeneration=f is null?new():Text(f.Generation),FeedHealthy=f is null?new():EsDailyField<EsDailyFlag>.Present(new(f.Healthy)),FeedReceipt=f is null?new():EsDailyField<EsDailySourceReceipt>.Present(Receipt(f,SourceId("DeclaredFeedHealth"),current.Provenance.ProducerVersion))}};
  markets.Observe(new FuturesMarketSourceObservation(i.Contract,data.SessionDate,generation,current.Ordinal,Utc(current.AvailableNs),Utc(current.AvailableNs),new(i.Contract,checked((uint)current.InstrumentId),current.PublisherId,TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures,data.SessionDate,new(Decimal(bid.Price),checked((uint)bid.Quantity),Decimal(ask.Price),checked((uint)ask.Quantity),0,0,current.ProviderSequence??0,Utc(current.EventNs),Utc(current.ReceiveNs)),new(Decimal(current.TradePrice!),checked((uint)current.TradeQuantity!.Value),current.ProviderSequence??0,Utc(current.EventNs),Utc(current.ReceiveNs))),new(false,false,generation,data.SessionDate,Utc(current.AvailableNs),current.Ordinal),"Saved.TypedOriginalSource",OriginalPayloadSha256:current.OriginalRowSha256){HealthObserved=false,SourceVersion="PreparedImmutable.Source.v1"});
  var trigger=new EsDailySnapshotCaptureTrigger("ResidentPrepared","MarketProjection",Guid.NewGuid(),generation,current.Ordinal,current.EventNs,current.AvailableNs,current.AvailableNs,current.AvailableNs);var m=markets.Read(trigger,i.Contract,data.SessionDate,current.AvailableNs)!.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;
  return prior with{Value=v with{Bid=m.Bid,Ask=m.Ask,BidSize=m.BidSize,AskSize=m.AskSize,Spread=m.Spread,LastTrade=m.LastTrade,LastTradeSize=m.LastTradeSize,QuoteReceipt=m.QuoteReceipt,TradeReceipt=m.TradeReceipt,FeedGeneration=f is null?new():Text(f.Generation),FeedHealthy=f is null?new():EsDailyField<EsDailyFlag>.Present(new(f.Healthy)),FeedReceipt=f is null?new():EsDailyField<EsDailySourceReceipt>.Present(Receipt(f,SourceId("DeclaredFeedHealth"),"IFM.InMemoryCSharp.PreparedPublications.v2")),EventCoverageReceipt=f is null?new():EsDailyField<EsDailySourceReceipt>.Present(Receipt(f,SourceId("DeclaredFixedEconomicCoverage"),template.Configuration.Value?.CalendarCoveragePolicy.Value??"Unavailable"))}};
 }
 string SourceId(string suffix)=>data.Classification+"."+suffix;
 EsDailyCanonicalValue SourceQualification(bool complete,bool observedNative=false)=>new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{["classification"]=new EsDailyCanonicalValue.String(data.Classification.ToString()),["observedNativePublication"]=new EsDailyCanonicalValue.Boolean(observedNative),["availabilityModeled"]=new EsDailyCanonicalValue.Boolean(current.Provenance.AvailabilityModeled),["availabilityModel"]=new EsDailyCanonicalValue.String(current.Provenance.AvailabilityModel),["originalSourcePrefixComplete"]=new EsDailyCanonicalValue.Boolean(complete),["subsetOrdinal"]=new EsDailyCanonicalValue.String(current.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)),["originalArchiveOrdinal"]=new EsDailyCanonicalValue.String(current.OriginalSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)),["originalRowSha256"]=new EsDailyCanonicalValue.String(current.OriginalRowSha256!),["sourceSha256"]=new EsDailyCanonicalValue.String(current.Provenance.SourceSha256)}.ToImmutableArray());
 EsDailySourceReceipt Receipt(BacktestingPreparedFeedPublication f,string id,string version)=>new(){SourceId=Text(id),SourceVersion=Text(version),SourceEpoch=Text(f.Generation),SourceOrdinal=N(f.Sequence),EventNs=N(f.EventNs),ObservedNs=N(f.EventNs),AvailableNs=N(f.AvailableNs),PayloadSha256=Text(f.Generation==data.PreparedReadinessModel?.ModelId?data.PreparedReadinessModel.SourceSha256:data.FeedPublicationsSha256!),ClockDomain=Text("UTC")};
 static EsDailyField<EsDailyH2Manifest> Clock(EsDailyField<EsDailyH2Manifest> f)=>f.Value is{} v?f with{Value=v with{ClockId=v.ClockId.Value switch{"Bull.ATRmax10"=>Text(EsDailyNativeClockIdentity.Bull),"Bear.Fixed15"=>Text(EsDailyNativeClockIdentity.Bear),_=>v.ClockId}}}:f;
 static ImmutableDictionary<string,EsDailyCanonicalValue> Declarations(BacktestingPreparedPolicyDeclarations p)
 {
  var b=ImmutableDictionary.CreateBuilder<string,EsDailyCanonicalValue>();if(p.ProtectionConstruction is{} recipe)b[EsDailyProtectionConstructionRecipeCodec.ExtensionKey]=EsDailyProtectionConstructionRecipeCodec.Write(recipe);if(p.MarketCalculation is{} market)b["ES.Daily.ResolvedMarketCalculationPolicy.v1"]=market;if(p.CohortPolicy is{} cohort)b["ES.Daily.ResolvedCohortPolicy.v1"]=cohort;if(p.RiskPolicy is{} risk)b["ES.Daily.ResolvedRiskPolicy.v1"]=risk;if(p.FundingRecipe is{} funding)b["ES.Daily.ResolvedFundingRecipe.v1"]=funding;return b.ToImmutable();
 }
}





