using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Ordered complete-frame calculation. No orders, persistence, service resolution or clock reads.</summary>
public static class EsDailySessionCalculation
{
    const long Second = 1_000_000_000;
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static EsDailySessionDefinition ObserveUnavailable(EsDailySessionDefinition current, EsDailySourceFrame frame, bool allowRecovery = false)
    {
        if (frame.Ordinal != current.LastOrdinal + 1 || frame.EventNs <= 0 || frame.EventNs < current.LastEventNs
            || frame.Price <= 0 || frame.Price % .25m != 0 || frame.Size <= 0)
            throw new ArgumentException("ES_DAILY.SOURCE_FRAME_INVALID");
        var now = DateTime.UnixEpoch.AddTicks(frame.EventNs / 100);
        var next = current with { LastOrdinal = frame.Ordinal, LastEventNs = frame.EventNs, LastPrice = frame.Price,
            SourceInputsIncomplete = true, Completed = now >= current.Activation.FlattenUtc,
            BullWave = current.BullWave is null ? null : current.BullWave with { SourceFactsCompleteSinceDc = false },
            BearWave = current.BearWave is null ? null : current.BearWave with { SourceFactsCompleteSinceDc = false } };
        if (!allowRecovery) return next;
        var previous = current.InputRecovery;
        var starting = previous is null || previous.VerifiedAtNs > 0;
        next = ResetPath(next) with { InputRecovery = new(
            starting ? (previous?.Episode ?? 0) + 1 : previous!.Episode,
            starting ? frame.EventNs : previous!.FirstUnavailableNs, frame.EventNs, 0, 0,
            previous?.HadRthUnavailable == true || now >= current.Activation.RthOpenUtc) };
        // Prices remain genuine and ordered even when EMA/ATR receipts are not
        // qualified. Preserve actual RTH open/VWAP and volume response context.
        return PriceContext(next, frame, now);
    }

    public static EsDailySessionDefinition Observe(EsDailySessionDefinition current, EsDailySourceFrame frame, IEsDailyNativeDetector detector,
        bool requireCurrentCohort = false, bool entryAllowed = true, bool allowRecovery = false)
        => ObserveCore(current,frame,detector,requireCurrentCohort,entryAllowed,allowRecovery,false);

    /// <summary>Fact-only source calculation; original receipt absence is retained for operators, never an entry admission.</summary>
    public static EsDailySessionDefinition ObserveFacts(EsDailySessionDefinition current,EsDailySourceFrame frame,IEsDailyNativeDetector detector)
    {
        if(!current.Activation.CaptureOnly)throw new InvalidOperationException("ES_DAILY.FACT_ONLY_ACTIVATION_REQUIRED");
        return ObserveCore(current,frame,detector,false,false,false,true);
    }

    /// <summary>Independent factual clocks: only the Bull detector needs causal entry ATR to initialize.
    /// The Bear clock retains its existing fixed fifteen-point definition without inheriting the Bull bootstrap gate.</summary>
    public static EsDailySessionDefinition ObserveFacts(EsDailySessionDefinition current,EsDailySourceFrame frame,
        IEsDailyNativeDetector bullDetector,IEsDailyNativeDetector bearDetector)
    {
        if(!current.Activation.CaptureOnly)throw new InvalidOperationException("ES_DAILY.FACT_ONLY_ACTIVATION_REQUIRED");
        ArgumentNullException.ThrowIfNull(bullDetector);ArgumentNullException.ThrowIfNull(bearDetector);
        return ObserveCore(current,frame,bullDetector,false,false,false,true,bearDetector);
    }

    static EsDailySessionDefinition ObserveCore(EsDailySessionDefinition current, EsDailySourceFrame frame, IEsDailyNativeDetector detector,
        bool requireCurrentCohort, bool entryAllowed, bool allowRecovery,bool factOnly,IEsDailyNativeDetector? bearDetector=null)
    {
        var indicators = frame.Indicators;
        if (frame.Ordinal != current.LastOrdinal + 1 || frame.EventNs <= 0 || frame.EventNs < current.LastEventNs
            || frame.Price <= 0 || frame.Price % .25m != 0 || frame.Size <= 0 || indicators is null
            || !factOnly&&(indicators.BarEndNs <= 0 || indicators.PublishedNs < indicators.BarEndNs || indicators.PublishedNs > frame.EventNs
                || indicators.EmaEventId == Guid.Empty && indicators.EmaEventLogId <= 0
                || indicators.AtrEventId == Guid.Empty && indicators.AtrEventLogId <= 0)
            || !factOnly&&new[] { indicators.Ema20, indicators.Ema50, indicators.Ema200, indicators.Atr14 }.Any(value => !double.IsFinite(value) || value <= 0))
            throw new ArgumentException("ES_DAILY.SOURCE_FRAME_INVALID");
        var now = DateTime.UnixEpoch.AddTicks(frame.EventNs / 100);
        var currentCohort = EsDailyIndicatorCohort.IsCurrent(frame, allowPublicationDelay: true);
        if (allowRecovery && requireCurrentCohort && !currentCohort)
        {
            if (current.SourceInputsIncomplete) return ObserveUnavailable(current, frame, true);
            // A proven preceding cohort during independent publication is causal
            // data, not a missing source. Keep wave/price state but reject entry
            // at this observation; never bridge a real gap with this exception.
            entryAllowed = false;
        }
        if (allowRecovery && current.SourceInputsIncomplete && requireCurrentCohort)
        {
            var recovery = current.InputRecovery ?? new EsDailyInputRecovery(1, current.LastEventNs, current.LastEventNs, 0, 0,
                DateTime.UnixEpoch.AddTicks(current.LastEventNs / 100) >= current.Activation.RthOpenUtc);
            // A gap cannot produce a DC/extension by connecting prices across
            // unknown indicator state. Initialize both clocks from qualified data.
            if (recovery.QualifiedFromNs == 0) current = ResetPath(current);
            current = current with { SourceInputsIncomplete = !entryAllowed,
                InputRecovery = recovery with { QualifiedFromNs = recovery.QualifiedFromNs == 0 ? frame.EventNs : recovery.QualifiedFromNs,
                    VerifiedAtNs = entryAllowed ? frame.EventNs : 0 } };
        }
        var next = current with { LastOrdinal = frame.Ordinal, LastEventNs = frame.EventNs, LastPrice = frame.Price,
            SourceInputsIncomplete = current.SourceInputsIncomplete || !allowRecovery && requireCurrentCohort && now >= current.Activation.RthOpenUtc
                && !EsDailyIndicatorCohort.IsCurrent(frame, allowPublicationDelay: true) };
        if (current.Completed) return next;
        if (now >= current.Activation.FlattenUtc)
        {
            next = FinishWave(next, current.BullWave, EsDailyHistoryClock.Bull, current.LastEventNs, false);
            next = FinishWave(next, current.BearWave, EsDailyHistoryClock.Bear, current.LastEventNs, false);
            return next with { Completed = true };
        }
        next = PriceContext(next, frame, now);
        if (current.HasPrecedingDownDc)
            next = frame.Price < current.DownDcPathLow
                ? next with { DownDcPathLow = frame.Price, VariationFromDownLow = 0 }
                : next with { VariationFromDownLow = current.VariationFromDownLow + Math.Abs((double)(frame.Price - current.LastPrice)) };
        var bullInputKnown=!factOnly||double.IsFinite(indicators.Atr14)&&indicators.Atr14>0;
        if(!bullInputKnown){current=current with{BullNative=null,BullWave=current.BullWave is {} uncertain?uncertain with{SourceFactsCompleteSinceDc=false}:null};next=next with{BullNative=current.BullNative,BullWave=current.BullWave};}
        var bull = bullInputKnown?detector.Advance(next.Id.Contract, next.Id.Date, now, (double)frame.Price, Math.Max(indicators.Atr14, 10), current.BullNative):null;
        var bear = (bearDetector??detector).Advance(next.Id.Contract, next.Id.Date, now, (double)frame.Price, 15, current.BearNative);
        List<EsDailyEntryDecision>? candidates = factOnly ? null : new();
        next = Clock(next, frame, now, current.LastEventNs, EsDailyHistoryClock.Bull, current.BullNative, bull, candidates, requireCurrentCohort,factOnly);
        next = Clock(next, frame, now, current.LastEventNs, EsDailyHistoryClock.Bear, current.BearNative, bear, candidates, requireCurrentCohort,factOnly);
        var nextBull=bull??current.BullNative;var nextBear=bear??current.BearNative;
        if(!ReferenceEquals(next.BullNative,nextBull)||!ReferenceEquals(next.BearNative,nextBear))next=next with{BullNative=nextBull,BearNative=nextBear};
        // Fact-only observation never creates entries or applies legacy capacity decisions.
        if(factOnly)return next;
        candidates ??= new();
        if (requireCurrentCohort && !EsDailyIndicatorCohort.IsCurrent(frame, allowPublicationDelay: true))
            candidates = candidates.Select(value => value with { Accepted = false, Reason = "ES_DAILY.ENTRY_INDICATOR_COHORT_UNAVAILABLE" }).ToList();
        if (!entryAllowed || next.SourceInputsIncomplete)
            candidates = candidates.Select(value => value with { Accepted = false, Reason = "ES_DAILY.ENTRY_SOURCE_NOT_LIVE" }).ToList();
        var eligible = candidates.Count(value => value.Accepted);
        candidates = candidates.Select(value => !value.Accepted ? value
            : value with { Accepted = current.CapacityDecisionId is null && eligible == 1,
                Reason = current.CapacityDecisionId is not null ? "ES_DAILY.CAPACITY_BUSY"
                    : eligible > 1 ? "ES_DAILY.SIMULTANEOUS_CONFLICT" : value.Reason }).ToList();
        return next with { Decisions = next.Decisions.Concat(candidates).ToArray(),
            CapacityDecisionId = candidates.SingleOrDefault(value => value.Accepted)?.Id ?? next.CapacityDecisionId };
    }

    static EsDailySessionDefinition ResetPath(EsDailySessionDefinition state) => state with {
        BullNative = null, BearNative = null, BullWave = null, BearWave = null,
        HasPrecedingDownDc = false, DownDcPathLow = 0, VariationFromDownLow = 0 };

    static EsDailySessionDefinition PriceContext(EsDailySessionDefinition state, EsDailySourceFrame frame, DateTime now)
    {
        state = Pressure(state, frame);
        return now < state.Activation.RthOpenUtc ? state : state with {
            RthFirstPrice = state.RthFirstPrice ?? frame.Price,
            RthPriceVolume = state.RthPriceVolume + (double)frame.Price * frame.Size, RthVolume = state.RthVolume + frame.Size };
    }

    static EsDailySessionDefinition Pressure(EsDailySessionDefinition state, EsDailySourceFrame frame)
    {
        if (state.Activation.SourceResolution == "CompletedSecondBars.v1")
            return state with { PressureBars = EsDailyPriceVolume.Append(state.PressureBars, frame.EventNs, (double)frame.Price, frame.Size) };
        var second = frame.EventNs / Second * Second;
        var bars = state.PressureBars;
        if (state.UnfinishedSecondVolume > 0 && second > state.UnfinishedSecondNs)
            bars = EsDailyPriceVolume.Append(bars, state.UnfinishedSecondNs + Second,
                state.UnfinishedSecondClose, state.UnfinishedSecondVolume);
        return state with { PressureBars = bars, UnfinishedSecondNs = second, UnfinishedSecondClose = (double)frame.Price,
            UnfinishedSecondVolume = (second == state.UnfinishedSecondNs ? state.UnfinishedSecondVolume : 0) + frame.Size };
    }

    static EsDailySessionDefinition Clock(EsDailySessionDefinition state, EsDailySourceFrame frame, DateTime now, long precedingSourceNs,
        EsDailyHistoryClock clock, FuturesItiSignalV2ReadModel? previous, FuturesItiSignalV2ReadModel? signal,
        List<EsDailyEntryDecision>? candidates, bool requireCurrentCohort,bool factOnly)
    {
        var wave = clock == EsDailyHistoryClock.Bull ? state.BullWave : state.BearWave;
        if (wave is not null&&frame.Price<wave.MinimumSinceDc)wave=wave with{MinimumSinceDc=frame.Price};
        if (signal is { IntrinsicTimeMode: IntrinsicTimeModeType.TrendDirectionChanged } && previous is not null)
        {
            state = FinishWave(state, wave, clock, precedingSourceNs, true);
            var direction = signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1;
            var ema = frame.Indicators;
            var rth = now >= state.Activation.RthOpenUtc && LocalMinute(now) < 945;
            var strong = clock == EsDailyHistoryClock.Bull && direction == 1 && ema.Ema20 > ema.Ema50 && ema.Ema50 > ema.Ema200
                || clock == EsDailyHistoryClock.Bear && direction == -1 && ema.Ema20 < ema.Ema50 && ema.Ema50 < ema.Ema200;
            strong &= !requireCurrentCohort || EsDailyIndicatorCohort.IsCurrent(frame, allowPublicationDelay: true);
            EsDailyGuardInput? features = null;
            if (clock == EsDailyHistoryClock.Bull && direction == 1 && state.HasPrecedingDownDc
                && (factOnly ? state.RthFirstPrice is not null && state.RthVolume>0 : strong && rth && LocalMinute(now) < 660))
            {
                var vwap = state.RthVolume > 0 ? state.RthPriceVolume / state.RthVolume : (double)frame.Price;
                features = new(ema.Atr14 / signal.Threshold,
                    state.VariationFromDownLow > 0 ? (double)(frame.Price - state.DownDcPathLow) / state.VariationFromDownLow : 0,
                    ((double)frame.Price - vwap) / signal.Threshold,
                    (double)(frame.Price - state.RthFirstPrice!.Value) / signal.Threshold);
                if(!factOnly)state = state with { MorningRows = state.MorningRows.Append(new(frame.EventNs, features.AtrRatio,
                    features.ReversalEfficiency, features.VwapDistanceT, features.RthReturnT, null)).ToArray() };
            }
            if (clock == EsDailyHistoryClock.Bull && direction == -1)
                state = state with { HasPrecedingDownDc = true, DownDcPathLow = frame.Price, VariationFromDownLow = 0 };
            wave = new() { Direction = direction, DcOrdinal = frame.Ordinal, DcNs = frame.EventNs, DcPrice = frame.Price,
                Threshold = signal.Threshold, Indicators = ema, StrongEmaAtDc = strong, RthDc = rth,
                MinimumSinceDc = frame.Price, GuardInput = features, DcSourceTuple = EsDailyWaveSourceFacts.Tuple(frame), SourceFactsCompleteSinceDc = true };
        }
        else if (wave is not null && signal is { IntrinsicTimeMode: IntrinsicTimeModeType.TrendOvershootExtended }
            && (signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1) == wave.Direction && !wave.FirstExtensionObserved)
        {
            wave = wave with { FirstExtensionObserved = true, MorningConsumed = true,
                FirstExtension = wave.FirstExtension ?? EsDailyWaveSourceFacts.Tuple(frame) };
            if (!state.Activation.CaptureOnly && wave.RthDc && wave.StrongEmaAtDc && LocalMinute(now) >= 810
                && LocalMinute(now) < (clock == EsDailyHistoryClock.Bull ? 900 : 945))
                candidates!.Add(Decision(state, frame, wave, clock, clock == EsDailyHistoryClock.Bull ? EsDailyPolicyIds.BullFade : EsDailyPolicyIds.BearExtension,
                    -1, null, clock == EsDailyHistoryClock.Bull ? (wave.DcPrice + frame.Price) / 2 : null));
        }
        // Facts are retained independently of all entry/window/preparation decisions.
        if (wave is not null) wave = EsDailyWaveSourceFacts.Observe(wave, frame);
        if (clock == EsDailyHistoryClock.Bull && wave is { GuardInput: { } input }
            && (factOnly || !wave.FirstExtensionObserved && LocalMinute(now) < 660) && frame.Ordinal > wave.DcOrdinal)
        {
            if ((!factOnly||wave.SourceFactsCompleteSinceDc==true) && wave.First15DownsideT is null && (double)frame.Price >= (double)wave.DcPrice + .15 * wave.Threshold)
            {
                var downside = (double)Math.Max(0, wave.DcPrice - wave.MinimumSinceDc) / wave.Threshold;
                wave = wave with { First15DownsideT = downside };
                state = state with { MorningRows = state.MorningRows.Select(row => row.DcNs == wave.DcNs ? row with { First15DownsideT = downside } : row).ToArray() };
            }
            if (!state.Activation.CaptureOnly && !wave.MorningConsumed)
            {
                var g = state.Activation.Guard;
                var fraction = EsDailyCalculations.MorningFraction(new(input.AtrRatio, input.ReversalEfficiency, input.VwapDistanceT, input.RthReturnT),
                    new(g.AtrQ40, g.EfficiencyQ40, g.VwapQ80, g.RthReturnQ80, g.DownsideQ60), wave.First15DownsideT);
                if (fraction is null) wave = wave with { MorningConsumed = true };
                else if ((double)frame.Price >= (double)wave.DcPrice + (double)fraction.Value * wave.Threshold)
                {
                    candidates!.Add(Decision(state, frame, wave, clock, EsDailyPolicyIds.Morning, 1, fraction,
                        EsDailyCalculations.MorningBullLogicalEntryCap(wave.DcPrice,wave.Threshold)));
                    wave = wave with { MorningConsumed = true };
                }
            }
        }
        if (clock == EsDailyHistoryClock.Bear && state.Activation.MorningBear is { IsResearchedPolicy: true } policy
            && wave is { Direction: -1, StrongEmaAtDc: true, RthDc: true, FirstExtensionObserved: false, MorningConsumed: false }
            && LocalMinute(now) >= 570 && LocalMinute(now) < 660 && frame.Ordinal > wave.DcOrdinal
            && (double)frame.Price <= (double)wave.DcPrice - .5 * wave.Threshold)
        {
            // Consume the original crossing even when ATR/capacity rejects it: no late entry or same-wave retry.
            if (!state.Activation.CaptureOnly)
            {
                var decision = Decision(state, frame, wave, clock, EsDailyPolicyIds.MorningBear, -1, .5m, null);
                candidates!.Add(decision with { MorningBear = new(frame.Indicators, policy), TrailDistance = policy.TrailingDrawdownUsd / 50m,
                    Accepted = frame.Indicators.Atr14 >= (double)policy.MinimumSignalAtr,
                    Reason = frame.Indicators.Atr14 >= (double)policy.MinimumSignalAtr ? "BaselineMorningBearAtrQualified" : "ES_DAILY.MORNING_BEAR_ATR_BELOW_MINIMUM" });
            }
            wave = wave with { MorningConsumed = true };
        }
        if(clock==EsDailyHistoryClock.Bull)return ReferenceEquals(state.BullWave,wave)?state:state with{BullWave=wave};
        return ReferenceEquals(state.BearWave,wave)?state:state with{BearWave=wave};
    }

    static EsDailyEntryDecision Decision(EsDailySessionDefinition state, EsDailySourceFrame frame, EsDailyWaveCheckpoint wave,
        EsDailyHistoryClock clock, string policy, int tradeDirection, decimal? fraction, decimal? target)
    {
        var history = EsDailyHistoryCalculations.FailureContext(state.Activation.History, state.Id.Date,
            state.Activation.PriorEligibleSessions, clock, wave.Direction);
        var pv = state.PressureBars is { } bars ? EsDailyPriceVolume.Evaluate(bars, frame.EventNs, wave.Direction)
            : new EsDailyPriceVolumeResult(false, null, 0, null, 0, 0);
        var eligibility = EsDailyCalculations.FailureConditionedPressure(new(wave.Direction, tradeDirection, pv.Qualified,
            history.Qualified, pv.Activity, pv.Efficiency, history.Severity));
        return new()
        {
            Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-decision", state.Id.Format(), policy, frame.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Policy = policy, Clock = clock, WaveDirection = wave.Direction, TradeDirection = tradeDirection,
            DcOrdinal = wave.DcOrdinal, DcNs = wave.DcNs, DcPrice = wave.DcPrice, Threshold = wave.Threshold,
            SignalOrdinal = frame.Ordinal, SignalNs = frame.EventNs, SignalPrice = frame.Price,
            TrailDistance = EsDailyCalculations.ExecutableTrailDistance(wave.Threshold), SignalTarget = target, EntryFraction = fraction,
            DcIndicators = wave.Indicators,
            Pressure = new(pv.Qualified, pv.Activity, pv.Efficiency, pv.GapVolumeShare, pv.BaselineCoverageSeconds, pv.MaximumSourceNs,
                history.Qualified, history.Severity), Accepted = eligibility.Keep, Reason = eligibility.Reason
        };
    }

    static EsDailySessionDefinition FinishWave(EsDailySessionDefinition state, EsDailyWaveCheckpoint? wave,
        EsDailyHistoryClock clock, long endNs, bool nextDcObserved)
        => wave is not { RthDc: true } ? state : state with { HistoricalWaves = state.HistoricalWaves.Append(new(clock,
            wave.Direction, wave.DcNs, Math.Max(endNs, wave.DcNs), wave.FirstExtensionObserved,
            wave.FirstExtensionObserved || nextDcObserved)).ToArray() };
    static double LocalMinute(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Eastern).TimeOfDay.TotalMinutes;
}
