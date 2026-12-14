using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Ordered, resident simulation of the shared C# strategies. No actors, transport or application stores.</summary>
public sealed class ResearchReplay
{
    readonly ResearchConfiguration config;
    readonly ResearchRunIdentity identity;
    readonly ResearchExecutionSnapshot execution;
    readonly ResearchSessionCalendar calendar;
    readonly ResearchMetricsAccumulator metrics;
    readonly Dictionary<string, ResearchMetricsAccumulator> policyMetrics = new(StringComparer.Ordinal);
    readonly Dictionary<string, ResearchMetricsAccumulator> periodMetrics = new(StringComparer.Ordinal);
    ResearchMetricsAccumulator[] activePeriods = [];
    readonly EsDailyOriginalAsymmetricDetector detector = new();
    readonly List<EsDailyHistorySession> history = [];
    readonly ResearchChartSampler charts;
    ResearchChartSampler? dayCharts;
    readonly List<ResearchMarker> dayMarkers = [];
    readonly List<ResearchMarker> markers = [];
    readonly Action<ResearchSnapshot> publish;
    readonly Action<ResearchFill> journal;
    readonly Action<ResearchMarker>? markerJournal;
    readonly Action<ResearchDayChart>? dayChartJournal;
    readonly Func<bool> stop;
    readonly Stopwatch wall = Stopwatch.StartNew();
    readonly Dictionary<DateOnly, EsDailyGuardSnapshot> guards = [];
    ResearchIndicators? indicators;
    ResearchIndicators.Bar? bar;
    EsDailySessionDefinition? state;
    ResearchSession? session;
    EsDailyEntryDecision? pending, filled;
    EsDailyPositionMonitoring? monitor;
    ResearchTradeContext? context;
    string contract = "", position = "";
    DateOnly date;
    long ordinal, lastSourceNs, nextSnapshotMs, sequence;
    bool scored;
    public long Rows { get; private set; }
    public int CompletedDays { get; private set; }
    public long CandidateCount { get; private set; }
    public double ReplayMilliseconds => wall.Elapsed.TotalMilliseconds;
    public ResearchSnapshot LastSnapshot { get; private set; } = null!;
    public ResearchMetricsAccumulator Metrics => metrics;
    public IReadOnlyList<EsDailyHistorySession> GeneratedHistory => history;
    public IReadOnlyDictionary<DateOnly, EsDailyGuardSnapshot> GeneratedGuards => guards;
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, ResearchMetric>> CaptureAllPeriodMetrics()
        => periodMetrics.ToDictionary(x => x.Key, x => x.Value.CaptureMetrics());

    public ResearchReplay(ResearchConfiguration config, ResearchRunIdentity identity,
        Action<ResearchSnapshot> publish, Action<ResearchFill> journal, Func<bool> stop, Action<ResearchMarker>? markerJournal = null,
        Action<ResearchDayChart>? dayChartJournal = null)
    {
        this.config = config; this.identity = identity; this.publish = publish; this.journal = journal; this.stop = stop;
        this.markerJournal = markerJournal; this.dayChartJournal = dayChartJournal;
        calendar = new(config.MarketCalendar);
        charts = new(config.MaximumChartPoints, config.InitialCapitalUsd);
        execution = new("ES.Research.TradePrice.NextEvent.v1", 50, .25m, config.CommissionPerSideUsd,
            config.SlippageTicksPerSide, config.SlippageTreatment, "NextEligibleRecordedEvent;StopsAtObservedPrice;StopBeforeTarget", $"FixedContracts:{config.Contracts}")
        { CommissionSchedule = config.CommissionSchedule.Select(x => new ResearchCommissionRate(x.FromDate, x.PerSideUsd)).ToArray() };
        metrics = new(config.InitialCapitalUsd, config.StartDate, config.EndDateInclusive, execution,
            config.Files.SelectMany(f => f.Sessions).Where(s => s.Eligible && s.Date >= config.StartDate && s.Date <= config.EndDateInclusive)
                .Select(s => s.Date).Distinct().Order().ToArray());
        foreach (var policy in new[] { "ES.Daily.MorningBull.GuardedEntry.v1", "ES.Daily.AfternoonBull.ExtensionFade.v1", "ES.Daily.AfternoonBear.ExtensionShort.v1" })
            policyMetrics[policy] = new(config.InitialCapitalUsd, config.StartDate, config.EndDateInclusive, execution, EligibleDates(config.StartDate, config.EndDateInclusive));
    }

    public ResearchSnapshot Run()
    {
        try
        {
            config.Validate();
            foreach (var input in config.Files)
            {
                if (stop()) return Snapshot("Stopped");
                var sessions = input.Sessions.ToDictionary(s => s.Date);
                var isRaw = input.Format == "EsTrades16.v1";
                var recordBytes = isRaw ? 16 : 32;
                using var reader = new BinaryReader(ResearchConfiguration.OpenVerified(input.Path, input.Sha256));
                if (reader.BaseStream.Length % recordBytes != 0) throw new InvalidDataException("RESEARCH.TRUNCATED_RECORD");
                if (contract != input.Contract) { FinishDay(); indicators = new(input.Contract, calendar); bar = null; contract = input.Contract; date = default; }
                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    var startNs = reader.ReadInt64();
                    var open = reader.ReadInt32() / 4m;
                    var high = isRaw ? open : reader.ReadInt32() / 4m;
                    var low = isRaw ? open : reader.ReadInt32() / 4m;
                    var close = isRaw ? open : reader.ReadInt32() / 4m;
                    var size = isRaw ? reader.ReadUInt32() : checked((long)reader.ReadUInt64());
                    var ns = isRaw ? startNs : startNs + ResearchIndicators.Second;
                    if (ns < lastSourceNs || close <= 0 || size <= 0 || low <= 0 || high < low || close < low || close > high)
                        throw new InvalidDataException("RESEARCH.SOURCE_ORDER_OR_VALUE_INVALID");
                    var local = TimeZoneInfo.ConvertTimeFromUtc(ResearchIndicators.Utc(startNs), ResearchIndicators.Eastern);
                    var day = DateOnly.FromDateTime(local);
                    if (local.Hour >= 18) day = day.AddDays(1);
                    if (day > config.EndDateInclusive) { FinishDay(); VerifyScoredCoverage(); return Snapshot("Completed"); }
                    lastSourceNs = ns; Rows++;
                    if (!sessions.TryGetValue(day, out var currentSession)) throw new InvalidDataException("RESEARCH.UNDECLARED_SESSION");
                    if (day != date)
                    {
                        FinishDay();
                        date = day; session = currentSession; ordinal = 0;
                        if (input.Warmup?.TryGetValue(day.ToString("yyyy-MM-dd"), out var seed) == true)
                        { indicators = new(contract, calendar); indicators.Warmup(seed); bar = null; }
                        BeginDay(input.Format);
                    }
                    var bucket = startNs / (300 * ResearchIndicators.Second) * (300 * ResearchIndicators.Second);
                    if (bar is not null && bar.Start != bucket) { indicators!.Enqueue(bar); bar = null; }
                    bar = bar is null ? new(bucket, open, high, low, close, isRaw ? startNs : ns - 100)
                        : bar with { High = Math.Max(bar.High, high), Low = Math.Min(bar.Low, low), Close = close, LastNs = isRaw ? startNs : ns - 100 };
                    var expected = (isRaw ? ns - ResearchIndicators.Second : startNs) / (300 * ResearchIndicators.Second) * (300 * ResearchIndicators.Second);
                    var evidence = indicators!.At(ns, expected);
                    ordinal++;
                    if (scored)
                    {
                        // Market observation precedes its simulated fills; never mark a new fill against the preceding tick.
                        metrics.ObserveMark(ns, date, contract, close);
                        foreach (var scoped in policyMetrics.Values) scoped.ObserveMark(ns, date, contract, close);
                        foreach (var scoped in activePeriods) scoped.ObserveMark(ns, date, contract, close);
                    }
                    if (state is not null && !state.Completed)
                    {
                        var at = ResearchIndicators.Utc(ns);
                        if (evidence is null && scored && session!.Eligible && at >= state.Activation.RthOpenUtc && at < state.Activation.FlattenUtc)
                            throw new InvalidDataException("RESEARCH.SCORED_RTH_INDICATORS_UNAVAILABLE");
                        // Before a genuine full EMA cohort exists, do not fabricate neutral indicators or score entries.
                        if (evidence is not null)
                        {
                            if (state.LastOrdinal == 0 && ordinal > 1) state = state with { LastOrdinal = ordinal - 1 };
                            if (state.LastOrdinal != ordinal - 1) throw new InvalidDataException("RESEARCH.INDICATOR_COHORT_GAP");
                            Step(new(ordinal, ns, close, size, evidence));
                        }
                        else if (state.LastOrdinal > 0)
                        {
                            if (session!.Eligible && at < state.Activation.FlattenUtc) throw new InvalidDataException("RESEARCH.INDICATOR_COHORT_UNAVAILABLE");
                            state = EsDailySessionCalculation.ObserveUnavailable(state, new(ordinal, ns, close, size, null!));
                        }
                    }
                    if (scored)
                    {
                        charts.Observe(ns, Rows, close, contract, metrics.ClosedEquityUsd, metrics.MarkedEquityUsd, metrics.CurrentDrawdownUsd);
                        dayCharts?.Observe(ns, Rows, close, contract, metrics.ClosedEquityUsd, metrics.MarkedEquityUsd, metrics.CurrentDrawdownUsd);
                    }
                    if ((Rows & 1023) == 0 && wall.ElapsedMilliseconds >= nextSnapshotMs)
                    {
                        nextSnapshotMs = wall.ElapsedMilliseconds + 1000;
                        if (stop()) return Snapshot("Stopped");
                        Snapshot("Running");
                    }
                }
            }
            FinishDay();
            VerifyScoredCoverage();
            return Snapshot("Completed");
        }
        catch (Exception error)
        {
            try { Snapshot("Failed", error.Message); }
            catch { /* Diagnostic publication must not replace the original replay failure. */ }
            throw;
        }
    }

    void BeginDay(string format)
    {
        if (monitor is not null) throw new InvalidDataException("RESEARCH.CROSS_SESSION_POSITION_NOT_FLAT");
        pending = filled = null; context = null;
        scored = date >= config.StartDate && date <= config.EndDateInclusive;
        dayCharts = scored ? new(config.MaximumChartPoints, config.InitialCapitalUsd) : null;
        dayMarkers.Clear();
        activePeriods = scored ? new[] { Period(date.ToString("yyyy"), new(date.Year, 1, 1), new(date.Year, 12, 31)),
            Period(date.ToString("yyyy-MM"), new(date.Year, date.Month, 1), new(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month))),
            Period(date.ToString("yyyy-MM-dd"), date, date) } : [];
        var prior = history.Where(h => h.Eligible && h.Date < date).TakeLast(5).ToArray();
        var scope = ResearchIndicators.Id(config.SourceLineage + "|" + identity.SourceSha256);
        var id = new EsDailySessionEntityId(scope, date, contract, config.SourceLineage);
        var guard = Guard(scope);
        if (scored && session!.Eligible && guard is null) throw new InvalidDataException("RESEARCH.SIX_MONTH_CALIBRATION_INCOMPLETE");
        state = new()
        {
            Id = id,
            Activation = new()
            {
                SourceEpoch = ResearchIndicators.Id(id.Format()), CaptureOnly = !scored || !session!.Eligible || guard is null,
                SourceResolution = format == "EsTrades16.v1" ? "RawTrades.v1" : "CompletedSecondBars.v1",
                RthOpenUtc = ResearchIndicators.At(date, 9, 30),
                FlattenUtc = ResearchIndicators.At(date, session!.EarlyClose ? 12 : 15, session.EarlyClose ? 45 : 55),
                CalendarVersion = calendar.Id, Guard = guard!,
                History = new(new(scope, config.SourceLineage), history.Count, prior, []),
                PriorEligibleSessions = prior.Select(h => h.Date).ToArray()
            }
        };
    }

    EsDailyGuardSnapshot? Guard(Guid scope)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        if (guards.TryGetValue(month, out var cached)) return cached;
        if (month.AddMonths(-6) < config.CalibrationStartDate) return null;
        var expected = config.ExpectedSessions.Where(s => s.Date >= month.AddMonths(-6) && s.Date < month && s.Eligible).Select(s => s.Date).Order().ToArray();
        var sessions = history.Where(h => h.Date >= month.AddMonths(-6) && h.Date < month && h.Eligible).ToArray();
        if (!expected.SequenceEqual(sessions.Select(s => s.Date).Order()))
            throw new InvalidDataException("RESEARCH.EXPECTED_CALIBRATION_SESSION_MISSING");
        if (sessions.Length == 0 || sessions.Where(h => h.Eligible).Sum(h => h.MorningRows.Length) == 0) return null;
        var definition = new EsDailyHistoryDefinition(new(scope, config.SourceLineage), history.Count, sessions, []);
        var cuts = EsDailyHistoryCalculations.Guard(definition, month, sessions.Select(h => h.Date).ToArray());
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(sessions, ResearchConfiguration.Json)));
        return guards[month] = new()
        {
            ForecastMonth = month, HistoryStart = month.AddMonths(-6), HistoryFenceHash = hash,
            CalculationEventId = ResearchIndicators.Id($"{scope}|{month}|{hash}"), Reference = new(scope, 1, config.StrategyBundle, hash),
            AtrQ40 = cuts.AtrQ40, EfficiencyQ40 = cuts.EfficiencyQ40, VwapQ80 = cuts.VwapQ80,
            RthReturnQ80 = cuts.RthReturnQ80, DownsideQ60 = cuts.DownsideQ60,
            HistoryWaves = sessions.Where(s => s.Eligible).Sum(s => s.MorningRows.Length),
            MaximumEvidenceNs = sessions.Select(s => s.CompletedThroughNs).DefaultIfEmpty().Max()
        };
    }

    void Step(EsDailySourceFrame frame)
    {
        var before = state!;
        var next = EsDailySessionCalculation.Observe(before, frame, detector);
        bool Extended(bool bull) => bull
            ? !ReferenceEquals(before.BullNative, next.BullNative) && next.BullNative?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended
            : !ReferenceEquals(before.BearNative, next.BearNative) && next.BearNative?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended;
        if (scored)
        {
            void NativeMarker(string clock, FuturesItiSignalV2ReadModel? previous, FuturesItiSignalV2ReadModel? current)
            {
                if (!ReferenceEquals(previous, current) && current is not null)
                {
                    var kind = current.IntrinsicTimeMode == IntrinsicTimeModeType.TrendDirectionChanged ? "DC"
                        : current.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended ? "Extension" : null;
                    if (kind is not null) Marker(new(frame.EventNs, frame.Price, clock + "." + kind + "." + current.IntrinsicTimeTrend, "", config.DetectorPolicy));
                }
            }
            NativeMarker("Bull", before.BullNative, next.BullNative);
            NativeMarker("Bear", before.BearNative, next.BearNative);
        }
        var source = new EsDailyMonitoringFrame(before.Activation.SourceEpoch, contract, date, frame.Ordinal, frame.EventNs, frame.Price, frame.Size,
            Extended(true), next.BullNative?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1,
            Extended(false), next.BearNative?.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1);
        var released = false;
        if (pending is { } decision)
        {
            var end = EsDailyDecisionSourceVerifier.EntryWindowEnd(before.Activation, decision)!.Value;
            var wave = decision.Policy == "ES.Daily.AfternoonBear.ExtensionShort.v1" ? next.BearWave : next.BullWave;
            var fill = ExecutionPrice(frame.Price, decision.TradeDirection);
            var target = decision.Policy == "ES.Daily.AfternoonBear.ExtensionShort.v1" ? fill - 7.5m : decision.SignalTarget;
            if (frame.EventNs < ResearchIndicators.Ns(end) && frame.EventNs < ResearchIndicators.Ns(before.Activation.FlattenUtc)
                && (decision.Policy == "ES.Daily.MorningBull.GuardedEntry.v1" || wave?.DcOrdinal == decision.DcOrdinal)
                && target is not null && decision.TradeDirection * (target.Value - fill) > 0)
            {
                var evidence = new EsDailyEntryEvidence { SessionId = before.Id, Decision = decision,
                    SourceEpoch = before.Activation.SourceEpoch, EntryWindowEndUtc = end, FlattenAtUtc = before.Activation.FlattenUtc };
                monitor = EsDailyMonitoring.Start(evidence, ResearchIndicators.Id(decision.Id.ToString("N")), fill, frame.EventNs,
                    frame.Ordinal, decision.TrailDistance, true, end);
                position = decision.Id.ToString("N"); filled = decision;
                context = new()
                {
                    DcNs = decision.DcNs, SignalNs = decision.SignalNs, DcPrice = decision.DcPrice,
                    LockedThreshold = decision.Threshold, InitialStopPrice = monitor.Stop, TargetPrice = monitor.Target,
                    AtDc = Indicator(decision.DcIndicators, decision.DcNs), AtEntry = Indicator(frame.Indicators, frame.EventNs),
                    ParameterReferences = [config.StrategyBundle, config.DetectorPolicy], Coverage = ["SimulatedExecution;NotApplicationAcceptedFills"]
                };
                Fill(new(position + ":open", position, decision.Policy, contract, decision.TradeDirection, "Open", config.Contracts,
                    frame.EventNs, date, fill, config.Commission(date) * config.Contracts, SlippageUsd(), context));
                Marker(new(frame.EventNs, fill, "Entry", position, decision.Policy));
            }
            else released = true;
            pending = null;
        }
        if (monitor is not null)
        {
            monitor = EsDailyMonitoring.Observe(monitor, source);
            if (monitor.ExitReason is not null)
            {
                var fill = ExecutionPrice(frame.Price, -monitor.Direction);
                Fill(new(position + ":close", position, filled!.Policy, contract, monitor.Direction, "Close", config.Contracts,
                    frame.EventNs, date, fill, config.Commission(date) * config.Contracts, SlippageUsd(), context! with { ExitReason = monitor.ExitReason }));
                Marker(new(frame.EventNs, fill, "Exit", position, filled.Policy));
                monitor = null; filled = null; released = true;
            }
        }
        if (released)
        {
            // Frozen research convention releases capacity on the close/no-fill row; it is not a broker settlement claim.
            before = before with { CapacityDecisionId = null };
            next = EsDailySessionCalculation.Observe(before, frame, detector);
        }
        foreach (var candidate in next.Decisions.Skip(before.Decisions.Length))
        { CandidateCount++; if (candidate.Accepted) pending = candidate; }
        state = next;
    }

    decimal ExecutionPrice(decimal price, int side) => config.SlippageTreatment == "InFillPrice"
        ? price + side * config.SlippageTicksPerSide * .25m : price;
    decimal SlippageUsd() => config.SlippageTicksPerSide * .25m * 50 * config.Contracts;
    static ResearchIndicatorContext Indicator(EsDailyIndicatorEvidence e, long at) => new(at, e.BarEndNs, e.PublishedNs,
        e.Ema20, e.Ema50, e.Ema200, e.Atr14, $"ResearchCausalBar:{e.EmaEventId:N}:{e.AtrEventId:N}");
    DateOnly[] EligibleDates(DateOnly start, DateOnly end) => config.Files.SelectMany(f => f.Sessions)
        .Where(s => s.Eligible && s.Date >= start && s.Date <= end).Select(s => s.Date).Distinct().Order().ToArray();
    ResearchMetricsAccumulator Period(string key, DateOnly start, DateOnly end)
    {
        if (periodMetrics.TryGetValue(key, out var existing)) return existing;
        start = start < config.StartDate ? config.StartDate : start;
        end = end > config.EndDateInclusive ? config.EndDateInclusive : end;
        return periodMetrics[key] = new(metrics.ClosedEquityUsd, start, end, execution, EligibleDates(start, end));
    }
    void Fill(ResearchFill fill)
    {
        metrics.RecordFill(fill); policyMetrics[fill.Policy].RecordFill(fill);
        foreach (var scoped in activePeriods) scoped.RecordFill(fill);
        journal(fill);
    }
    void Marker(ResearchMarker marker)
    {
        markers.Add(marker); markerJournal?.Invoke(marker);
        if (markers.Count > 4096) markers.RemoveRange(0, markers.Count - 2048);
        if (scored)
        {
            dayMarkers.Add(marker);
            if (dayMarkers.Count > 65536) dayMarkers.RemoveRange(0, dayMarkers.Count - 65536);
        }
    }
    void VerifyScoredCoverage()
    {
        var expected = config.Files.SelectMany(f => f.Sessions)
            .Where(s => s.Eligible && s.Date >= config.StartDate && s.Date <= config.EndDateInclusive).Select(s => s.Date).Order().ToArray();
        var actual = metrics.CaptureDailyEquity().Select(d => d.ValueDate).Order().ToArray();
        if (!expected.SequenceEqual(actual)) throw new InvalidDataException("RESEARCH.SCORED_SESSION_COVERAGE_MISSING");
    }
    void FinishDay()
    {
        if (state is null || session is null) return;
        if (session.ExpectedRows > 0 && ordinal != session.ExpectedRows)
            throw new InvalidDataException($"RESEARCH.SESSION_RECORD_COUNT_MISMATCH:{date}:{ordinal}!={session.ExpectedRows}");
        if (session.Eligible && !state.Completed)
            throw new InvalidDataException($"RESEARCH.ELIGIBLE_HISTORY_SESSION_INCOMPLETE:{date}");
        var complete = state.Completed && monitor is null;
        if (scored && session.Eligible)
        {
            metrics.CompleteDay(date, complete, complete ? null : "IncompleteSourceOrOpenPosition");
            foreach (var scoped in policyMetrics.Values) scoped.CompleteDay(date, complete, complete ? null : "IncompleteSourceOrOpenPosition");
            foreach (var scoped in activePeriods) scoped.CompleteDay(date, complete, complete ? null : "IncompleteSourceOrOpenPosition");
            if (!complete && !config.AllowIncompleteScoredDays) throw new InvalidDataException($"RESEARCH.INCOMPLETE_SCORED_DAY:{date}");
            CompletedDays++;
        }
        if (state.Completed)
        {
            history.Add(new()
            {
                Date = date, Contract = contract, Eligible = session.Eligible, EligibilityReason = "ManifestCoverageAndCompletedSession",
                SourceLineage = config.SourceLineage, SourceResolution = state.Activation.SourceResolution,
                SourceOrdinal = state.LastOrdinal, CompletedThroughNs = state.LastEventNs,
                CompletionEventId = ResearchIndicators.Id($"ResearchCompletion|{contract}|{date}|{identity.SourceSha256}"),
                CompletionStreamVersion = 1, CompletionEventLogId = date.DayNumber,
                Waves = state.HistoricalWaves, MorningRows = state.MorningRows
            });
        }
        if (monitor is not null) throw new InvalidDataException("RESEARCH.UNFLATTENED_POSITION");
        if (scored && dayCharts is not null && dayChartJournal is not null)
        {
            var points = dayCharts.Capture();
            dayChartJournal(new(1, "Research", identity, date, points.Prices, points.Equities, dayMarkers.ToArray())
            { Metrics = periodMetrics[date.ToString("yyyy-MM-dd")].CaptureMetrics() });
        }
        state = null;
    }

    ResearchSnapshot Snapshot(string status, string? failure = null)
    {
        var values = metrics.CaptureMetrics();
        var chart = charts.Capture();
        LastSnapshot = new()
        {
            RunId = identity.RunId, Generation = identity.Generation, Sequence = ++sequence, Status = status,
            RequestedStart = config.StartDate, RequestedEnd = config.EndDateInclusive, ThroughNs = lastSourceNs,
            Identity = identity, Execution = execution, Metrics = values, PricePoints = chart.Prices, EquityPoints = chart.Equities,
            PeriodMetrics = periodMetrics.Where(x => x.Key.Length <= 7 || x.Key == date.ToString("yyyy-MM-dd"))
                .ToDictionary(x => x.Key, x => x.Value.CaptureMetrics()),
            StrategyMetrics = policyMetrics.ToDictionary(x => x.Key, x => x.Value.CaptureMetrics()),
            Markers = markers.TakeLast(2048).ToArray(), Positions = metrics.CaptureTrades().TakeLast(2048).ToArray(),
            DailyEquity = metrics.CaptureDailyEquity().ToArray(),
            Coverage = ["SimulatedResearch;NoApplicationBrokerOrLedger", "CausalGeneratedSixMonthAndPriorSessionHistory", "OriginalAsymmetricDetector", "FixedContractsSizing", "MarginAndApplicationRiskNotSimulated", "TradePriceExecution;NotBidAskQueueExecution", "StrategyMetricsAreAttributedCombinedPortfolioTrades;NotIndependentStrategySimulations", "IndicatorCalendar:" + calendar.Id],
            Failure = failure
        };
        publish(LastSnapshot);
        return LastSnapshot;
    }

}

public sealed record ResearchDayChart(int Version, string Mode, ResearchRunIdentity Identity, DateOnly ValueDate,
    ResearchPricePoint[] PricePoints, ResearchEquityPoint[] EquityPoints, ResearchMarker[] Markers)
{
    public string[] Coverage { get; init; } = ["DisplayExtremaReduced;NotAllTicks", "MarkersBoundedToLatest65536;FullJournalRetained"];
    public IReadOnlyDictionary<string, ResearchMetric> Metrics { get; init; } = new Dictionary<string, ResearchMetric>();
}
