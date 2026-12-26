using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;

namespace Ifm.InMemoryCSharp;

public sealed record WaveRunResult(Guid RunId,string CaseId,string Classification,bool FinancialExecutionEnabled,
    int SourceRows,int TradeRows,int ItiTriggers,int PriceMilestoneTriggers,ImmutableArray<EsDailyStrategySnapshot> Snapshots,
    ImmutableArray<EsDailyOperatorResult> Decisions,double WallMilliseconds,long AllocatedBytes,long ManagedHeapBytes,long IdlePrivateBytes,long SampledPeakPrivateBytes,long SampledIncrementBytes,
    string ExecutionOutcome,string QualificationScope,ImmutableArray<FaultEvidence> FaultEvidence);

/// <summary>Case-local C# capture/evaluation. Normal source calculation, milestones and five policies; no broker/service resolution.</summary>
public sealed class WaveRunner
{
    readonly FaultScriptDispatcher script;
    readonly bool observe=true;
    public WaveRunner(){script=FaultScriptDispatcher.NoFault;}
    public WaveRunner(FaultScriptDispatcher script){this.script=script;}
    public WaveRunner(FaultScriptDispatcher script,bool observe){this.script=script;this.observe=observe;}
    static readonly EsDailyCanonicalLimits Limits=new(128,1024*1024,100000);
    public async Task<WaveRunResult> RunAsync(PreparedWave prepared,Guid runId,FaultDispatcher? faults=null,CancellationToken token=default)
    {
        if(runId==Guid.Empty)throw new ArgumentException("Fresh run identity required.");faults??=FaultDispatcher.NoFault;
        var started=Stopwatch.GetTimestamp();var allocated=GC.GetTotalAllocatedBytes(false);
        await using var memory=new CaseMemorySampler();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(120));token=deadline.Token;
        var identity=new ReplayGeneration(runId,1);var clock=new ReplayTimeProvider(Utc(prepared.Source[0].ReceiveNs),identity,128);
        var epoch=Id(runId.ToString("N")+"/SourceEpoch");var scope="IM/"+runId.ToString("N");
        var native=new HistoricalNativeSnapshotAdapter(new(runId,prepared.Day,prepared.Contract,"RawWithInitialBarCalibration.v1"),
            new(){CaptureOnly=true,SourceEpoch=epoch,RthOpenUtc=Utc(prepared.RthOpenNs).UtcDateTime,FlattenUtc=Utc(prepared.FlattenNs).UtcDateTime,SourceResolution="RawTrades.v1"},Limits,32);
        var sink=new Sink();
        using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>TimeProvider.System.GetUtcNow()+TimeSpan.FromSeconds(5),Limits,128,256);
#if IM_CANDIDATE_POLICY
        var observer=observe?new PreparedWorkflowFaultObserver(script,prepared):null;sink.Observer=observer;
        var workflow=new EsDailySnapshotWorkflow(sink,PhysicalNs,Limits,"PhysicalUtc",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Limits),financialHandoff:null,observer:observer);
#else
        var workflow=new EsDailySnapshotWorkflow(sink,PhysicalNs,Limits,"PhysicalUtc",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Limits));
#endif
        var reader=new PreparedSourceViewReader(prepared,native,scope);var dispatch=new Dispatcher(workflow);
        var ingress=new EsDailySnapshotIngress(reader,dispatch,_=>Mapping(),Limits,256);
        var serial=new EsDailySerializedSnapshotIngress(ingress,new(1,8*1024*1024,TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(5)),TimeProvider.System);
        await serial.StartAsync(token);
        int tradeRows=0,itis=0,milestones=0;
        try{
        foreach(var row in prepared.Source)
        {
            token.ThrowIfCancellationRequested();Advance(clock,Utc(row.ReceiveNs));faults.Hit(FaultPoint.BeforeSource,row.Ordinal);
            if(row.Action!="T")continue;
            tradeRows++;var available=row.ReceiveNs;var indicatorsReady=prepared.PublishedIndicatorsNs<=row.EventNs;
            native.Observe(new(tradeRows,row.EventNs,row.TradePrice,row.Size,new(){Atr14=prepared.Atr[row.Ordinal],
                Ema20=indicatorsReady?prepared.Ema20:0,Ema50=indicatorsReady?prepared.Ema50:0,Ema200=indicatorsReady?prepared.Ema200:0,
                BarEndNs=indicatorsReady?prepared.BarEndNs:0,PublishedNs=indicatorsReady?prepared.PublishedIndicatorsNs:row.EventNs}){OriginalSourceOrdinal=tradeRows},
                new("SyntheticControlled.PreparedAvailability.v1","1",prepared.Context.SourceSha256,prepared.Context.SourceSha256,available),
                new(indicatorsReady,indicatorsReady,indicatorsReady,true));
            faults.Hit(FaultPoint.AfterSource,row.Ordinal);
            if(row.EventNs<prepared.OpeningNs)continue;
            var update=native.CurrentSourceUpdate;
            var price=EsDailyNativeMilestonePublication.Extract(update.Facts,update.OriginalPrefixComplete,update.BullSignal is not null||update.BearSignal is not null);
            async Task Capture(string source,FuturesItiSignalV2ReadModel? signal,EsDailyNativeMilestoneObservation? milestone)
            {
                faults.Hit(FaultPoint.BeforeCapture,row.Ordinal);
                var trigger=new EsDailySnapshotCaptureTrigger("InMemoryCSharp",scope,Id(runId.ToString("N")+"/"+source+"/"+row.Ordinal),epoch.ToString("D"),tradeRows,row.EventNs,available,available,available,
                    PublicationKind:milestone?.SourceKind??"SyntheticControlled.ExistingAsymmetricIti.v1",PublicationId:milestone?.TechnicalIdentity,PayloadSha256:row.Hash,
                    TriggerFacts:EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points","OriginalControlledSource",ExactText:row.TradePrice.ToString(CultureInfo.InvariantCulture))),
                        Size=EsDailySnapshotCapture.Number(row.Size,"contracts"),Mode=signal is null?new():EsDailyField<string>.Present(signal.IntrinsicTimeMode.ToString()),Trend=signal is null?new():EsDailyField<string>.Present(signal.IntrinsicTimeTrend.ToString())}),
                    InstrumentFacts:prepared.InstrumentAt(row.Ordinal,available),SignalCreatedNs:available,OriginalCreatedOnNs:row.EventNs,GeneratedNs:available,ClockDomain:"UTC");
                reader.Set(row.EventNs,available,tradeRows,row.Hash,milestone);
                var receipt=await serial.ReceiveAsync(new(trigger,milestone is null?EsDailyDeliveryKind.CaseFeedCompletion:EsDailyDeliveryKind.CaseFeedPriceObservation),token);
                if(receipt.Disposition!="Queued")throw new InvalidDataException("IM.WORKFLOW.DISPATCH_FAILED:"+receipt.Disposition);
                await serial.Dispatcher.WhenIdleAsync().WaitAsync(token);
                if(serial.LastDispatchReceipt?.Disposition!="Dispatched")throw new InvalidDataException("IM.WORKFLOW.ACTUAL_DISPATCH_FAILED");
            }
            if(update.BullSignal is not null){itis++;await Capture("Bull",update.BullSignal,null);}
            if(update.BearSignal is not null){itis++;await Capture("Bear",update.BearSignal,null);}
            if(price is{CoveredByActualIti:false}){milestones++;await Capture("Milestone",null,price);}
        }
        }finally{using var join=new CancellationTokenSource(TimeSpan.FromSeconds(5));await serial.StopAsync(join.Token);}
        if(native.LegacyEntryDecisions!=0||workflow.AuditFailureCount!=0||sink.Decisions.Count!=sink.Snapshots.Count*5)throw new InvalidDataException("IM.ACTUAL_DECISION_COVERAGE");
        var snapshots=sink.Snapshots.ToImmutableArray();var results=sink.Decisions.ToImmutableArray();
        var observerFailed=false;
#if IM_CANDIDATE_POLICY
        observer?.ObserveFailures(workflow.ObserverFailures);observerFailed=workflow.ObserverFailureCount>0;
#endif
        memory.Sample();
        return new(runId,prepared.Context.CaseId,"SyntheticControlled",false,prepared.Source.Length,tradeRows,itis,milestones,snapshots,results,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds,GC.GetTotalAllocatedBytes(false)-allocated,GC.GetTotalMemory(false),memory.IdleBytes,memory.PeakBytes,Math.Max(0,memory.PeakBytes-memory.IdleBytes),
            observerFailed||results.Any(r=>r.ExecutionStatus==EsDailyExecutionStatus.Failed)?"EvaluationError":results.Any(r=>r.BusinessDecision==EsDailyBusinessDecision.RiskApproved)?"IntentApproved.ExecutionDisabled":"NoTradeOrUnavailable",
            "NonfinancialSourceToSnapshotAndFiveCSharpOperators; not a financial lifecycle or financial durability qualification",script.Evidence());
    }
    static void Advance(ReplayTimeProvider clock,DateTimeOffset target)
    {while(clock.NextTimerUtc is{} due&&due<=target){clock.AdvanceClockTo(due);clock.DispatchDueTimers(128);}clock.AdvanceClockTo(target);clock.DispatchDueTimers(128);}
    static long PhysicalNs()=>checked((DateTimeOffset.UtcNow.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
    static DateTimeOffset Utc(long ns)=>new(DateTime.UnixEpoch.AddTicks(ns/100));
    static Guid Id(string value)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0,16));
    static EsDailyClockMapping Mapping(){EsDailyNumber N(long n)=>new(EsDailyNumericType.Int64,"nanoseconds","Identity",ExactText:n.ToString(CultureInfo.InvariantCulture));return new("Identity","1","UTC","UTC","PhysicalUtc",N(0),N(0),N(1),N(1));}
    sealed class Sink:IEsDailySnapshotDecisionSink
    {public readonly ConcurrentQueue<EsDailyStrategySnapshot> Snapshots=[];public readonly ConcurrentQueue<EsDailyOperatorResult> Decisions=[];
#if IM_CANDIDATE_POLICY
        public PreparedWorkflowFaultObserver? Observer;
#endif
        public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot s,CancellationToken t){Snapshots.Enqueue(s);return ValueTask.CompletedTask;}
        public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken t){Decisions.Enqueue(r);
#if IM_CANDIDATE_POLICY
            Observer?.ObserveActual(r);
#endif
            return ValueTask.CompletedTask;}}
    sealed class Dispatcher(EsDailySnapshotWorkflow workflow):IEsDailySnapshotCommandDispatcher
    {public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand c,CancellationToken t)=>workflow.EvaluateAsync(c,t);}
    public sealed class PreparedSourceViewReader(PreparedWave prepared,HistoricalNativeSnapshotAdapter native,string scope):IEsDailySnapshotSourceViewReader
    {
        long eventNs,available,ordinal;string sourceHash="";EsDailyNativeMilestoneObservation? milestone;
        readonly EsDailySnapshotMarketMemory markets=new(64);
        public void Set(long e,long a,long o,string hash,EsDailyNativeMilestoneObservation? m){eventNs=e;available=a;ordinal=o;sourceHash=hash;milestone=m;}
        public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)
        {
            if(trigger.SourceOrdinal!=ordinal||trigger.EventNs!=eventNs||trigger.KnowledgeCutNs!=available)throw new InvalidDataException("IM.CURSOR.EXACT_CUT_REQUIRED");
            var current=native.CurrentSourceUpdate;
            var row=prepared.SourceByHash[sourceHash];var sizes=prepared.QuoteSizes[(int)row.Ordinal-1];
            var originalIdentity=prepared.SourceIdentities[(int)row.Ordinal-1];
            var marketGeneration=prepared.Context.OpeningSnapshots[0].Market.Value?.FeedGeneration.Value??throw new InvalidDataException("IM.SOURCE.DECLARED_MARKET_GENERATION_REQUIRED");
            markets.Observe(new FuturesMarketSourceObservation(prepared.Contract,prepared.Day,marketGeneration,row.Ordinal,Utc(row.ReceiveNs),Utc(row.ReceiveNs),
                new(prepared.Contract,originalIdentity.InstrumentId,originalIdentity.PublisherId,TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures,prepared.Day,
                    new(row.Bid,sizes.BidSize,row.Ask,sizes.AskSize,0,0,row.ProviderSequence,Utc(row.EventNs),Utc(row.ReceiveNs)),
                    new(row.TradePrice,row.Size,row.ProviderSequence,Utc(row.EventNs),Utc(row.ReceiveNs))),
                new(false,false,trigger.SourceEpoch!,prepared.Day,Utc(row.ReceiveNs),row.Ordinal),"SyntheticControlled.LoadedOriginalMbp10",OriginalPayloadSha256:row.Hash){HealthObserved=false,SourceVersion="VerifiedOriginalDBN3.MBP10.v1"});
            var originalMarket=markets.Read(trigger,prepared.Contract,prepared.Day,available)!.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;
            var publication=new EsDailyFactOnlyNativePublication(current.Facts,prepared.Contract,prepared.Day,sourceHash,null,null,"SyntheticControlled.PreparedInMemory.v1",prepared.Context.SourceSha256,current.OriginalPrefixComplete,
                PressureFacts:current.PriceVolume is{} pressureState?EsDailyPriceVolume.Measure(pressureState,eventNs):null);
            var facts=EsDailyRetainedFactsSnapshotAdapter.TryCreate(current.Facts,trigger,Limits)??throw new InvalidDataException("IM.SOURCE.CURRENT_FACTS_REQUIRED");
            facts=EsDailySnapshotWaveAbsencePublication.Apply(facts,current.Facts,current.OriginalPrefixComplete,trigger);
            var targets=facts.Targets.ToImmutableDictionary(pair=>pair.Key,pair=>
            {
                var s=pair.Value;
                var template=prepared.Bindings[s.Identity.StrategyCode];
                // Only prepared immutable non-wave bindings are reused. No opening wave/price/decision is copied.
                var result=s with{InstrumentSession=template.InstrumentSession,Configuration=template.Configuration,Catalog=template.Catalog,Preparation=template.Preparation,
                    FinancialObservation=template.FinancialObservation,PriorContext=template.PriorContext,Provenance=template.Provenance,
                    Extensions=s.Extensions.SetItems(template.Extensions.Where(p=>p.Key!="SP12.ManagedOpeningSeedAttachment.v1"))};
                if(template.ObservationCut.Value?.KnowledgeCutNs.Value?.ExactText is{} text&&long.Parse(text,CultureInfo.InvariantCulture)>available)
                    throw new InvalidDataException("IM.PREPARED_BINDING.NOT_AVAILABLE");
                if(s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&s.MorningBull.Value is{} mb&&template.MorningBull.Value is{} prior)
                    result=result with{MorningBull=result.MorningBull with{Value=mb with{Guard=prior.Guard,History=prior.History,Pressure=EsDailySnapshotPressurePublication.Create(publication,current.Facts.BullWave?.Direction)}}};
                if(s.Identity.StrategyCode==EsDailyStrategyCode.AfternoonBullFade&&s.AfternoonBullFade.Value is{} ab)
                    result=result with{AfternoonBullFade=result.AfternoonBullFade with{Value=ab with{History=template.AfternoonBullFade.Value?.History??new(),Pressure=EsDailySnapshotPressurePublication.Create(publication,current.Facts.BullWave?.Direction)}}};
                if(s.Identity.StrategyCode==EsDailyStrategyCode.AfternoonBearExtension&&s.AfternoonBearExtension.Value is{} ae)
                    result=result with{AfternoonBearExtension=result.AfternoonBearExtension with{Value=ae with{History=template.AfternoonBearExtension.Value?.History??new(),Pressure=EsDailySnapshotPressurePublication.Create(publication,current.Facts.BearWave?.Direction)}}};
                result=result with{Market=template.Market.Value is{} priorMarket?template.Market with{Value=priorMarket with{
                    Bid=originalMarket.Bid,Ask=originalMarket.Ask,BidSize=originalMarket.BidSize,AskSize=originalMarket.AskSize,
                    Spread=originalMarket.Spread,LastTrade=originalMarket.LastTrade,LastTradeSize=originalMarket.LastTradeSize,
                    QuoteReceipt=originalMarket.QuoteReceipt,TradeReceipt=originalMarket.TradeReceipt}}:template.Market};
                if(prepared.Publications is{} dataset&&result.Market.Value is{} publishedMarket)
                {
                    var health=dataset.FeedAt(row.Ordinal,available)??throw new InvalidDataException("IM.PUBLICATIONS.EXACT_FEED_CUT_REQUIRED");
                    var cohort=dataset.CohortAt(available);
                    result=result with{Market=result.Market with{Value=publishedMarket with{FeedGeneration=EsDailyField<string>.Present(health.Generation),FeedHealthy=EsDailyField<EsDailyFlag>.Present(new(health.Healthy)),
                        FeedReceipt=EsDailyField<EsDailySourceReceipt>.Present(dataset.FeedReceipt(health)),EventCoverageReceipt=EsDailyField<EsDailySourceReceipt>.Present(dataset.CalendarReceipt(health,publishedMarket.EventCoverageReceipt.Value!.SourceVersion.Value!)),CurrentIndicators=cohort is null?new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason="No authored cohort is available through the exact cut."}:EsDailyField<EsDailyIndicatorFacts>.Present(cohort)}}};
                }
                if(result.DcIndicators.Value is{} actual&&template.DcIndicators.Value is{} declared&&
                    PreparedWave.Integer(actual.PublishedNs)==prepared.PublishedIndicatorsNs&&prepared.PublishedIndicatorsNs<=eventNs)
                    result=result with{DcIndicators=result.DcIndicators with{Value=actual with{Warm=declared.Warm,Valid=declared.Valid,CohortId=declared.CohortId,
                        AvailableNs=declared.AvailableNs,EmaReceipt=declared.EmaReceipt,AtrReceipt=declared.AtrReceipt,CompletionPolicyId=declared.CompletionPolicyId}}};
                if(milestone is not null)result=EsDailyNativeMilestonePublication.Attach(result,milestone);
                return result;
            });
            return new(trigger.SourceEpoch!,ordinal,available,targets);
        }
    }
}

/// <summary>Coarse 50ms physical sampling; not an allocation total or an assertion of unsampled OS peak.</summary>
sealed class CaseMemorySampler:IAsyncDisposable
{
    readonly Process process=Process.GetCurrentProcess();readonly Timer timer;readonly object gate=new();long peak;
    public long IdleBytes{get;}public long PeakBytes=>Interlocked.Read(ref peak);
    public CaseMemorySampler(){IdleBytes=process.PrivateMemorySize64;peak=IdleBytes;timer=new(_=>Sample(),null,50,50);}
    public void Sample(){lock(gate){process.Refresh();var current=process.PrivateMemorySize64;if(current>peak)Interlocked.Exchange(ref peak,current);}}
    public async ValueTask DisposeAsync(){await timer.DisposeAsync();process.Dispose();}
}
