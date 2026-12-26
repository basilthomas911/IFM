using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;

namespace Ifm.InMemoryCSharp;

public sealed record NoTradeResult(string Schema,string CaseId,string FixtureSha256,Guid RunId,string Classification,
    ImmutableArray<EsDailyStrategySnapshot> Snapshots,ImmutableArray<EsDailyOperatorResult> Decisions,long ActualAcceptedLegacyDecisions,
    int FinancialHandoffRoutes,int FinancialSubmissionAttempts,int ExposureMutationRoutes,bool AccountUnchangedByCapabilityAbsence,
    string FinancialEvidenceScope,bool FinancialExecutionAllowed,bool LiveBrokerAllowed,double PhysicalMilliseconds);

/// <summary>Explicit IM06 API. Caller must release this case only after the profit and loss gates pass.
/// No financial handoff, broker, account, database or market-feed service is composed.</summary>
public static class NoTradeRunner
{
    public static async Task<NoTradeResult> RunAsync(PreparedNoTradeInput fixture,
        ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget> preparedPolicies,
        Guid runId,EsDailyCanonicalLimits limits,CancellationToken token=default)
    {
        var started=Stopwatch.GetTimestamp();NoTradeFixture.Validate(fixture.Input);var data=fixture.Input;
        if(runId==Guid.Empty||preparedPolicies.Count!=4||!preparedPolicies.Keys.Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order()))
            throw new InvalidDataException("IM.NOTRADE.FRESH_RUN_AND_NORMAL_POLICIES_REQUIRED");
        var epoch=runId;var scope="IM06/"+runId.ToString("N");
        var clock=new ReplayTimeProvider(data.PreparationAvailableUtc,new(runId,1),32);
        var native=new EsDailyFactOnlyNativeMemory(8);var calendar=new CmeFuturesMarketSessionCalendar();
        var intake=new EsDailyFactOnlyNativeIntake(native,calendar,clock,1);
        foreach(var row in data.Rows)
        {
            token.ThrowIfCancellationRequested();clock.AdvanceClockTo(row.AvailableUtc);
            var cohort=data.Cohorts.Single(c=>c.Id==row.CohortId);
            var cursor=new FuturesItiSourceCursor("GLBX.MDP3",(ushort)data.PublisherId,data.InstrumentId,epoch,row.Ordinal,row.Ordinal,row.EventUtc,row.AvailableUtc);
            var observation=new EsMorningFrozenObservation{SourceId=GuidFor(runId,row.Ordinal),EventTimestampNanoseconds=Ns(row.EventUtc),Size=row.Size,ContractVerified=true,TradeUsable=true,
                EmaObservationId=GuidFor(runId,100+row.Ordinal),Ema20=cohort.Ema20,Ema50=cohort.Ema50,Ema200=cohort.Ema200,EmaBarEndUtc=cohort.BarEndUtc,EmaPublishedAtUtc=cohort.PublishedUtc};
            var command=new GenerateFuturesItiSignalCommand(data.Contract,data.Session,TimeFrameType.Daily,row.EventUtc,(double)row.Price,0)
            {SourceCursor=cursor,CommandId=EsDailyNativeCommandFactory.SourceIdentity(data.Contract,data.Session,cursor),StrategyDelivery=FuturesItiDeliveryOrigin.CaseFeedIntake,
                InputsFrozen=true,VerifiedEpochStart=row.Ordinal==1,EsDailyInputs=new(observation,new DailyItiAtrThreshold(data.Contract,cohort.Atr14,cohort.BarEndUtc,cohort.PublishedUtc,row.Ordinal),data.Session)};
            await intake.ConsumeAsync([command],token).ConfigureAwait(false);
        }
        if(intake.SourceFailures!=0||!native.TryRead(epoch,data.TriggerOrdinal,out var publication)||publication is null)
            throw new InvalidDataException("IM.NOTRADE.ACTUAL_SOURCE_FAILURE: "+intake.LastSourceFailure);
        var last=data.Rows[^1];var cut=Ns(last.AvailableUtc);var triggerId=GuidFor(runId,1000);
        var instrument=Instrument(data,preparedPolicies,fixture.Sha256);
        var trigger=new EsDailySnapshotCaptureTrigger("InMemoryCSharp",scope,triggerId,epoch.ToString("D"),last.Ordinal,Ns(last.EventUtc),cut,cut,cut,
            PublicationKind:data.TriggerClassification,PayloadSha256:fixture.Sha256,TriggerFacts:P(new EsDailyTrigger{SourceId=T(data.CaseId),Price=D(last.Price),Size=N(last.Size,"contracts")}),
            InstrumentFacts:instrument,SignalCreatedNs:Ns(last.EventUtc),OriginalCreatedOnNs:Ns(last.EventUtc),GeneratedNs:cut,ClockDomain:"SyntheticControlled.ExplicitUTC.v1");
        var view=native.Read(trigger,limits,null)??throw new InvalidDataException("IM.NOTRADE.EXACT_CAPTURE_VIEW_REQUIRED");
        var current=Cohort(data.Cohorts.Single(c=>c.Id==last.CohortId),fixture.Sha256);
        var receipt=Receipt(data,fixture.Sha256,cut,last.Ordinal);
        var market=new EsDailyMarketFacts{Bid=D(data.Bid),Ask=D(data.Ask),BidSize=D(data.BidSize,"contracts"),AskSize=D(data.AskSize,"contracts"),Spread=D(data.Ask-data.Bid),LastTrade=D(last.Price),LastTradeSize=D(last.Size,"contracts"),
            QuoteReceipt=P(receipt),TradeReceipt=P(receipt),FeedGeneration=T(epoch.ToString("D")),FeedHealthy=P(new EsDailyFlag(true)),FeedContinuous=P(new EsDailyFlag(true)),FeedReceipt=P(receipt),CurrentIndicators=P(current),
            EconomicEvents=P(new EsDailyEconomicEventRoster()),EventCoverageStartNs=N(Ns(data.PreparationAvailableUtc),"nanoseconds"),EventCoverageEndNs=N(Ns(data.RthEndUtc),"nanoseconds"),EventCoverageReceipt=P(receipt with{SourceVersion=T(data.CalendarPolicy)})};
        var targets=preparedPolicies.ToImmutableDictionary(p=>p.Key,p=>p.Value with{InstrumentSession=instrument with{Value=instrument.Value! with{Windows=p.Value.InstrumentSession!.Value!.Windows}},Market=P(market)});
        var auxiliary=new EsDailySnapshotAuxiliaryPublication(trigger.Namespace,scope,data.Contract,data.Session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"SyntheticControlled.IM06.DeclaredPreparedInputs",cut,Ns(data.PreparationAvailableUtc),targets);
        var snapshots=EsDailySnapshotCapture.Capture(trigger,view,limits,[auxiliary]);
        var sink=new Sink();var deadline=DateTimeOffset.UtcNow.AddSeconds(5);
        using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>deadline,limits,4,16);
        // Deliberately no IEsDailySnapshotPostDecisionHandoff: financial routes cannot be resolved or invoked.
        var workflow=new EsDailySnapshotWorkflow(sink,()=>Ns(DateTime.UtcNow),limits,"Physical.UTC",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(limits));
        var one=new EsDailyNumber(EsDailyNumericType.Int64,"ratio",NoTradeFixture.Version,ExactText:"1");var zero=one with{ExactText="0"};
        var mapping=new EsDailyClockMapping("IM06.Identity.v1","1","UTC","UTC","Physical.UTC",zero,zero,one,one);
        await Task.WhenAll(snapshots.Select(s=>workflow.EvaluateAsync(new(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),mapping,s.Identity.EvaluationId),token).AsTask())).ConfigureAwait(false);
        if(workflow.AuditFailureCount!=0||sink.Results.Count!=20)throw new InvalidDataException("IM.NOTRADE.ACTUAL_DECISION_COVERAGE");
        return new("IFM.InMemoryCSharp.NoTradeResult.v1",data.CaseId,fixture.Sha256,runId,"SyntheticControlled",snapshots,sink.Results.OrderBy(r=>r.Identity.StrategyCode).ThenBy(r=>r.Operator).ToImmutableArray(),intake.AcceptedDecisions,
            0,0,0,true,"Actual capability absence: unchanged workflow has no financial handoff; no financial/broker/account root constructed or accessed. This is not a database balance or durability comparison.",false,false,Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
    static EsDailyField<EsDailyInstrumentSession> Instrument(NoTradeInput data,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget> policies,string hash)
    {
        var receipt=Receipt(data,hash,Ns(data.Rows[^1].AvailableUtc),1) with{SourceVersion=T("ES.Daily.ExchangeCalendar.v1")};
        return P(new EsDailyInstrumentSession{Contract=T(data.Contract),ValueDate=T(data.Session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)),CalendarId=T("CME"),CalendarVersion=T("ES.Daily.ExchangeCalendar.v1"),ExchangeTimezone=T("America/New_York"),
            RthStartNs=N(Ns(data.RthOpenUtc),"nanoseconds"),RthEndNs=N(Ns(data.RthEndUtc),"nanoseconds"),FlattenNs=N(Ns(data.FlattenUtc),"nanoseconds"),IsTradingSession=P(new EsDailyFlag(true)),IsHoliday=P(new EsDailyFlag(false)),IsShortened=P(new EsDailyFlag(false)),
            TickSize=D(.25m),Multiplier=D(50m,"USD/point"),Currency=T("USD"),Windows=P(new EsDailyWindowRoster{Items=policies.Values.SelectMany(p=>p.InstrumentSession!.Value!.Windows.Value!.Items).ToImmutableArray()}),RolloverReceipt=P(receipt),RolloverEffectiveNs=N(Ns(data.PreparationAvailableUtc),"nanoseconds")},receipt);
    }
    static EsDailyIndicatorFacts Cohort(NoTradeCohort cohort,string hash)
    {
        var receipt=new EsDailySourceReceipt{SourceId=T(cohort.Id),SourceVersion=T(NoTradeFixture.Version),PayloadSha256=T(hash),EventNs=N(Ns(cohort.BarEndUtc),"nanoseconds"),CalculatedNs=N(Ns(cohort.PublishedUtc),"nanoseconds"),AvailableNs=N(Ns(cohort.AvailableUtc),"nanoseconds"),SourceOrdinal=N(1,"recordOrdinal"),ClockDomain=T("SyntheticControlled.ExplicitUTC.v1")};
        return new(){Atr14=F(cohort.Atr14),Ema20=F((double)cohort.Ema20),Ema50=F((double)cohort.Ema50),Ema200=F((double)cohort.Ema200),CohortId=T(cohort.Id),IntervalNs=N(300_000_000_000,"nanoseconds"),BarEndNs=N(Ns(cohort.BarEndUtc),"nanoseconds"),PublishedNs=N(Ns(cohort.PublishedUtc),"nanoseconds"),AvailableNs=N(Ns(cohort.AvailableUtc),"nanoseconds"),Warm=P(new EsDailyFlag(true)),Valid=P(new EsDailyFlag(true)),EmaReceipt=P(receipt),AtrReceipt=P(receipt)};
    }
    static EsDailySourceReceipt Receipt(NoTradeInput data,string hash,long at,long ordinal)=>new(){SourceId=T(data.CaseId),SourceVersion=T(NoTradeFixture.Version),PayloadSha256=T(hash),EventNs=N(at,"nanoseconds"),ObservedNs=N(at,"nanoseconds"),AvailableNs=N(at,"nanoseconds"),SourceOrdinal=N(ordinal,"recordOrdinal"),ClockDomain=T("SyntheticControlled.ExplicitUTC.v1")};
    static Guid GuidFor(Guid run,long ordinal)=>new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("IM06/"+run.ToString("D")+"/"+ordinal.ToString(CultureInfo.InvariantCulture))).AsSpan(0,16));
    static long Ns(DateTime value)=>checked((value.Ticks-DateTime.UnixEpoch.Ticks)*100);
    static EsDailyField<T> P<T>(T value,EsDailySourceReceipt? receipt=null)where T:class=>EsDailyField<T>.Present(value,receipt);
    static EsDailyField<string> T(string value)=>P(value);
    static EsDailyField<EsDailyNumber> N(long value,string unit)=>P(new EsDailyNumber(EsDailyNumericType.Int64,unit,NoTradeFixture.Version,ExactText:value.ToString(CultureInfo.InvariantCulture)));
    static EsDailyField<EsDailyNumber> D(decimal value,string unit="points")=>P(new EsDailyNumber(EsDailyNumericType.Decimal,unit,NoTradeFixture.Version,ExactText:value.ToString(CultureInfo.InvariantCulture)));
    static EsDailyField<EsDailyNumber> F(double value)=>P(new EsDailyNumber(EsDailyNumericType.Float64,"points",NoTradeFixture.Version,BitsHex:BitConverter.DoubleToUInt64Bits(value).ToString("x16",CultureInfo.InvariantCulture)));
    sealed class Sink:IEsDailySnapshotDecisionSink
    {public ConcurrentQueue<EsDailyOperatorResult> Results=[];public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){Results.Enqueue(result);return ValueTask.CompletedTask;}}
}
