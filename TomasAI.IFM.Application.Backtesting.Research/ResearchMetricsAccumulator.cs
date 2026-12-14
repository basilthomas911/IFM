using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.Research;

/// <summary>Single-owner ordered simulation accounting. Hot marks visit open positions only;
/// display sampling never determines drawdown. No clocks, files, brokers or Application IDs.</summary>
public sealed class ResearchMetricsAccumulator
{
    sealed class Position(ResearchFill first)
    {
        internal readonly string Id = first.PositionId, Policy = first.Policy, Contract = first.Contract;
        internal readonly int Direction = first.Direction;
        internal readonly long EntryNs = first.TimeNs;
        internal decimal Open, Opened, OpeningNotional, Closed, ClosingNotional, AverageCost, Gross, Fees, Slippage, ChargedSlippage, Unrealized;
        internal decimal? Mark;
        internal long? ExitNs;
        internal ResearchTradeContext? Context;
        internal readonly List<ResearchFill> Fills = [];
    }
    readonly Dictionary<string, Position> positions = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<Position>> openByContract = new(StringComparer.Ordinal);
    readonly Dictionary<string, decimal> marks = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> fills = new(StringComparer.Ordinal);
    readonly List<ResearchDailyEquity> days = [];
    readonly ResearchExecutionSnapshot execution;
    readonly DateOnly start, end;
    readonly DateOnly[]? eligibleDates;
    long? firstNs;
    long throughNs;
    decimal gross, fees, slippage, chargedSlippage, unrealized, closedNet, closedPeak, markedPeak, closedDrawdown, markedDrawdown;
    decimal openQuantity, peakMargin, exposedNs, quantityNs;
    decimal closedNetWins, closedNetLosses, closedHoldingSeconds;
    int closedTrades, wins, losses, breakevens;
    int unmarkedOpenPositions;
    bool historicalMarksComplete = true;

    public ResearchMetricsAccumulator(decimal initialCapital, DateOnly requestedStart, DateOnly requestedEnd,
        ResearchExecutionSnapshot execution, IReadOnlyList<DateOnly>? eligibleValueDates = null)
    {
        if (initialCapital <= 0 || requestedStart == default || requestedEnd < requestedStart) throw new ArgumentException("RESEARCH.INVALID_CAPITAL_OR_RANGE");
        ArgumentNullException.ThrowIfNull(execution);
        if (execution.Multiplier <= 0 || execution.TickSize <= 0 || execution.CommissionPerContractPerSide < 0 || execution.SlippageTicksPerSide < 0
            || execution.SlippageTreatment is not (ResearchExecutionSnapshot.InFillPrice or ResearchExecutionSnapshot.SeparateCost)
            || execution.MarginRequirementPerContractUsd is <= 0 || !double.IsFinite(execution.AnnualRiskFreeRate))
            throw new ArgumentException("RESEARCH.INVALID_EXECUTION_MODEL");
        var schedule = execution.CommissionSchedule.OrderBy(value => value.EffectiveFrom).ToArray();
        if (schedule.Any(value => value.CommissionPerContractPerSide < 0) || schedule.Select(value => value.EffectiveFrom).Distinct().Count() != schedule.Length)
            throw new ArgumentException("RESEARCH.INVALID_COMMISSION_SCHEDULE");
        this.execution = execution with { CommissionSchedule = schedule };
        InitialCapitalUsd = initialCapital; start = requestedStart; end = requestedEnd; closedPeak = markedPeak = initialCapital;
        if (eligibleValueDates is not null)
        {
            eligibleDates = eligibleValueDates.ToArray();
            if (eligibleDates.Any(value => value < start || value > end) || !eligibleDates.SequenceEqual(eligibleDates.Distinct().Order()))
                throw new ArgumentException("RESEARCH.INVALID_ELIGIBLE_DAY_CALENDAR");
        }
    }
    public decimal InitialCapitalUsd { get; }
    public long ThroughNs => throughNs;
    public decimal GrossUsd => gross;
    public decimal FeesUsd => fees;
    public decimal ModeledSlippageUsd => slippage;
    public decimal NetUsd => gross - fees - chargedSlippage;
    public decimal MarkedEquityUsd => InitialCapitalUsd + NetUsd + unrealized;
    public decimal ClosedEquityUsd => InitialCapitalUsd + closedNet;
    public decimal CurrentDrawdownUsd => Math.Max(0, markedPeak - MarkedEquityUsd);
    public decimal OpenQuantity => openQuantity;

    public decimal CommissionFor(DateOnly valueDate, decimal quantity)
    {
        var rate = execution.CommissionPerContractPerSide;
        foreach (var item in execution.CommissionSchedule)
        { if (item.EffectiveFrom > valueDate) break; rate = item.CommissionPerContractPerSide; }
        return rate * quantity;
    }
    public decimal SlippageCostFor(decimal quantity) => execution.SlippageTicksPerSide * execution.TickSize * execution.Multiplier * quantity;

    public void RecordFill(ResearchFill fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        if (string.IsNullOrWhiteSpace(fill.FillId) || fill.FillId.Length > 256 || string.IsNullOrWhiteSpace(fill.PositionId) || fill.PositionId.Length > 256
            || string.IsNullOrWhiteSpace(fill.Policy) || string.IsNullOrWhiteSpace(fill.Contract) || fill.Direction is not (1 or -1)
            || fill.Kind is not ("Open" or "Close") || fill.Quantity <= 0 || fill.Price <= 0 || fill.TimeNs <= 0
            || fill.ValueDate < start || fill.ValueDate > end || fill.CommissionUsd < 0 || fill.ModeledSlippageUsd < 0
            || fill.CommissionUsd != CommissionFor(fill.ValueDate, fill.Quantity) || fill.ModeledSlippageUsd != SlippageCostFor(fill.Quantity))
            throw new ArgumentException("RESEARCH.INVALID_SIMULATED_FILL");
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fill)));
        if (fills.TryGetValue(fill.FillId, out var previous))
        { if (previous != digest) throw new InvalidDataException("RESEARCH.FILL_ID_CHANGED_FACTS"); return; }
        positions.TryGetValue(fill.PositionId, out var position);
        if (position is not null && (position.Policy != fill.Policy || position.Contract != fill.Contract || position.Direction != fill.Direction || position.ExitNs is not null)
            || fill.Kind == "Close" && (position is null || position.Open < fill.Quantity))
            throw new InvalidOperationException("RESEARCH.POSITION_FILL_MISMATCH");
        Advance(fill.TimeNs);
        if (position is null)
        {
            position = new(fill) { Context = Copy(fill.Context) };
            if (marks.TryGetValue(fill.Contract, out var mark)) position.Mark = mark;
            else unmarkedOpenPositions++;
            positions.Add(fill.PositionId, position);
            if (!openByContract.TryGetValue(fill.Contract, out var list)) openByContract.Add(fill.Contract, list = []);
            list.Add(position);
        }
        fills.Add(fill.FillId, digest);
        var oldUnrealized = position.Unrealized;
        if (fill.Kind == "Open")
        {
            position.AverageCost = (position.AverageCost * position.Open + fill.Price * fill.Quantity) / (position.Open + fill.Quantity);
            position.Open += fill.Quantity; position.Opened += fill.Quantity; position.OpeningNotional += fill.Price * fill.Quantity; openQuantity += fill.Quantity;
        }
        else
        {
            var realized = (fill.Price - position.AverageCost) * position.Direction * fill.Quantity * execution.Multiplier;
            position.Gross += realized; gross += realized; position.Open -= fill.Quantity; openQuantity -= fill.Quantity;
            position.Closed += fill.Quantity; position.ClosingNotional += fill.Price * fill.Quantity;
            if (fill.Context?.ExitReason is { } reason) position.Context = (position.Context ?? new()) with { ExitReason = reason };
        }
        position.Fees += fill.CommissionUsd; fees += fill.CommissionUsd;
        position.Slippage += fill.ModeledSlippageUsd; slippage += fill.ModeledSlippageUsd;
        if (execution.SlippageTreatment == ResearchExecutionSnapshot.SeparateCost)
        { position.ChargedSlippage += fill.ModeledSlippageUsd; chargedSlippage += fill.ModeledSlippageUsd; }
        position.Fills.Add(fill with { Context = Copy(fill.Context) });
        position.Unrealized = Unrealized(position); unrealized += position.Unrealized - oldUnrealized;
        if (position.Open == 0)
        {
            position.ExitNs = fill.TimeNs; openByContract[position.Contract].Remove(position);
            if (position.Mark is null) unmarkedOpenPositions--;
            var net = PositionNet(position); closedNet += net; closedTrades++;
            if (net > 0) { wins++; closedNetWins += net; } else if (net < 0) { losses++; closedNetLosses += net; } else breakevens++;
            closedHoldingSeconds += (fill.TimeNs - position.EntryNs) / 1_000_000_000m;
            closedPeak = Math.Max(closedPeak, ClosedEquityUsd); closedDrawdown = Math.Max(closedDrawdown, closedPeak - ClosedEquityUsd);
        }
        if (execution.MarginRequirementPerContractUsd is { } margin) peakMargin = Math.Max(peakMargin, openQuantity * margin);
        TrackMarkedEquity();
    }

    public void ObserveMark(long ns, DateOnly valueDate, string contract, decimal price)
    {
        if (ns <= 0 || valueDate < start || valueDate > end || string.IsNullOrWhiteSpace(contract) || price <= 0)
            throw new ArgumentException("RESEARCH.INVALID_MARK");
        Advance(ns); marks[contract] = price;
        if (openByContract.TryGetValue(contract, out var list))
            foreach (var position in list)
            {
                var before = position.Unrealized; if (position.Mark is null) unmarkedOpenPositions--;
                position.Mark = price; position.Unrealized = Unrealized(position); unrealized += position.Unrealized - before;
            }
        TrackMarkedEquity();
    }

    public void CompleteDay(DateOnly valueDate, bool coverageComplete, string? unavailableReason = null)
    {
        if (valueDate < start || valueDate > end || days.Count > 0 && valueDate <= days[^1].ValueDate)
            throw new ArgumentException("RESEARCH.DAILY_CHECKPOINT_OUT_OF_ORDER");
        var marked = historicalMarksComplete && unmarkedOpenPositions == 0;
        var complete = coverageComplete && marked;
        days.Add(new(valueDate, days.Count == 0 ? InitialCapitalUsd : days[^1].ClosingEquityUsd, MarkedEquityUsd, complete,
            complete ? null : unavailableReason ?? (marked ? "IncompleteInputCoverage" : "IncompleteMarkCoverage")));
    }

    public ResearchTrade[] CaptureTrades() => positions.Values.Select(position => new ResearchTrade(position.Id, position.Policy, position.Contract, position.Direction,
        position.Opened, position.Open, position.EntryNs, position.ExitNs, position.OpeningNotional / position.Opened,
        position.Closed == 0 ? null : position.ClosingNotional / position.Closed, position.Fees, position.Slippage, position.Gross, PositionNet(position), position.Unrealized,
        position.Open == 0 ? "Closed" : position.Closed > 0 ? "PartiallyClosed" : "Open", position.Open == 0 ? PositionNet(position) > 0 ? "Win" : PositionNet(position) < 0 ? "Loss" : "Breakeven" : null,
        Copy(position.Context)) { Fills = position.Fills.Select(value => value with { Context = Copy(value.Context) }).ToArray() }).ToArray();
    public ResearchDailyEquity[] CaptureDailyEquity() => days.ToArray();

    public IReadOnlyDictionary<string, ResearchMetric> CaptureMetrics()
    {
        var result = new Dictionary<string, ResearchMetric>(StringComparer.Ordinal);
        void Put(string key, decimal? value, string unit, string basis, string? reason = null) => result.Add(key, new(value?.ToString(CultureInfo.InvariantCulture), unit, basis, reason));
        void Ratio(string key, decimal numerator, decimal denominator, string basis, string reason) => Put(key, denominator == 0 ? null : numerator / denominator, "ratio", basis, denominator == 0 ? reason : null);
        Put("grossUsd", gross, "USD", "RealizedAverageCostFromSimulatedCloseFills"); Put("feesUsd", fees, "USD", "EachSimulatedFillCommissionOnce");
        Put("modeledSlippageUsd", slippage, "USD", execution.SlippageTreatment == ResearchExecutionSnapshot.InFillPrice ? "IncludedInFillPrice_ReportedOnly" : "SeparateCost_ChargedOnce");
        Put("netUsd", NetUsd, "USD", "RealizedGrossMinusAllFillFeesMinusSeparateCostOnly"); Put("unrealizedUsd", unrealized, "USD", "OpenQuantityLatestOrderedContractMark");
        Put("closedTrades", closedTrades, "count", "FullyClosedPositions"); Put("wins", wins, "count", "FullyClosedNetPositive"); Put("losses", losses, "count", "FullyClosedNetNegative"); Put("breakevens", breakevens, "count", "FullyClosedNetExactlyZero");
        Ratio("winRate", wins, closedTrades, "WinsDividedByAllClosedIncludingBreakeven", "NoClosedTrades");
        Put("averageWinnerUsd", wins == 0 ? null : closedNetWins / wins, "USD", "MeanClosedPositiveNet", wins == 0 ? "NoWinners" : null);
        Put("averageLoserUsd", losses == 0 ? null : closedNetLosses / losses, "USD", "MeanClosedNegativeNet", losses == 0 ? "NoLosers" : null);
        Put("expectancyUsd", closedTrades == 0 ? null : closedNet / closedTrades, "USD", "MeanAllClosedNetIncludingBreakeven", closedTrades == 0 ? "NoClosedTrades" : null);
        Ratio("profitFactor", closedNetWins, -closedNetLosses, "PositiveClosedNetDividedByAbsoluteNegativeClosedNet", "NoLosingTrades");
        Put("closedEquityUsd", ClosedEquityUsd, "USD", "InitialCapitalPlusFullyClosedPositionNet"); Put("closedDrawdownUsd", closedDrawdown, "USD", "PeakToTroughClosedEquityAtEveryPositionClose");
        var markReason = !historicalMarksComplete || unmarkedOpenPositions > 0 ? "IncompleteMarkCoverage" : null;
        Put("markedEquityUsd", markReason is null ? MarkedEquityUsd : null, "USD", "InitialCapitalPlusRealizedNetAndEveryOrderedMark", markReason);
        Put("markedDrawdownUsd", markReason is null ? markedDrawdown : null, "USD", "PeakToTroughEveryOrderedMarkAndFill_NotDisplaySamples", markReason);
        Put("openQuantity", openQuantity, "contracts", "RemainingSimulatedExecutedQuantity");
        Put("averageHoldingSeconds", closedTrades == 0 ? null : closedHoldingSeconds / closedTrades, "seconds", "MeanFirstOpenToFinalClose", closedTrades == 0 ? "NoClosedTrades" : null);
        Ratio("exposureFraction", exposedNs, firstNs is null ? 0 : throughNs - firstNs.Value, "TimeWithAnyOpenPositionDividedByObservedSpan", "NoObservedDuration");
        Put("quantitySeconds", quantityNs / 1_000_000_000m, "contract-seconds", "IntegralOpenQuantityOverOrderedObservationTime");
        Put("capitalReturn", markReason is null ? (MarkedEquityUsd - InitialCapitalUsd) / InitialCapitalUsd : null, "ratio", "MarkedNetDividedByInitialCapital", markReason);
        Put("marginReturn", execution.MarginRequirementPerContractUsd is null || peakMargin == 0 ? null : NetUsd / peakMargin, "ratio", "RealizedNetDividedByPeakSimultaneousRequiredMargin",
            execution.MarginRequirementPerContractUsd is null ? "HistoricalMarginNotDeclared" : peakMargin == 0 ? "NoRequiredMargin" : null);
        DailyMetrics(result);
        return result;
    }

    void DailyMetrics(Dictionary<string, ResearchMetric> result)
    {
        var reason = eligibleDates is null ? "EligibleDayCalendarNotDeclared" : days.Count == 0 ? "NoCompleteDailyEquity"
            : !days.Select(value => value.ValueDate).SequenceEqual(eligibleDates.Take(days.Count)) ? "MissingEligibleDay"
            : days.Any(value => !value.Complete) ? "IncompleteDailyEquity" : days.Any(value => value.OpeningEquityUsd <= 0) ? "NonPositiveOpeningEquity" : null;
        var returns = reason is null ? days.Select(value => (double)((value.ClosingEquityUsd - value.OpeningEquityUsd) / value.OpeningEquityUsd) - execution.AnnualRiskFreeRate / 252).ToArray() : [];
        var mean = returns.Length == 0 ? 0 : returns.Average();
        var variance = returns.Length < 2 ? 0 : returns.Sum(value => (value - mean) * (value - mean)) / (returns.Length - 1);
        var downside = returns.Length == 0 ? 0 : Math.Sqrt(returns.Sum(value => Math.Min(value, 0) * Math.Min(value, 0)) / returns.Length);
        void Add(string key, double? value, string basis, string? why)
        {
            if (value is { } number && !double.IsFinite(number)) { value = null; why = "NonFiniteResult"; }
            result.Add(key, new(value?.ToString("G17", CultureInfo.InvariantCulture), "ratio", basis, why));
        }
        var sampleReason = reason ?? (returns.Length < 2 ? "InsufficientCompleteDays" : null);
        Add("dailySharpe", sampleReason is null && variance > 0 ? mean / Math.Sqrt(variance) * Math.Sqrt(252) : null,
            "CompleteEligibleDailyNetReturnPrefix_SampleStd_Sqrt252_AnnualRiskFreeDiv252", sampleReason ?? (variance == 0 ? "ZeroReturnVariance" : null));
        Add("dailySortino", sampleReason is null && downside > 0 ? mean / downside * Math.Sqrt(252) : null,
            "CompleteEligibleDailyNetReturnPrefix_DownsideRmsAllDays_Sqrt252_AnnualRiskFreeDiv252", sampleReason ?? (downside == 0 ? "NoDownsideVariation" : null));
        var annualReason = reason ?? (days.Count == 0 ? "NoCompleteDays" : days[^1].ClosingEquityUsd <= 0 ? "NonPositiveClosingEquity" : null);
        Add("annualizedReturn", annualReason is null ? Math.Pow((double)(days[^1].ClosingEquityUsd / InitialCapitalUsd), 252d / days.Count) - 1 : null,
            "CompleteEligibleDayPrefix_Cagr252TradingDays_NoExternalFlows", annualReason);
    }

    void Advance(long ns)
    {
        if (ns < throughNs) throw new InvalidDataException("RESEARCH.OBSERVATION_TIME_REGRESSED");
        if (firstNs is null) firstNs = ns;
        var delta = ns - throughNs;
        if (throughNs != 0 && openQuantity > 0)
        {
            exposedNs += delta; quantityNs += delta * openQuantity;
            if (delta > 0 && unmarkedOpenPositions > 0) historicalMarksComplete = false;
        }
        throughNs = ns;
    }
    decimal Unrealized(Position value) => value.Open == 0 || value.Mark is null ? 0 : (value.Mark.Value - value.AverageCost) * value.Direction * value.Open * execution.Multiplier;
    static decimal PositionNet(Position value) => value.Gross - value.Fees - value.ChargedSlippage;
    void TrackMarkedEquity() { markedPeak = Math.Max(markedPeak, MarkedEquityUsd); markedDrawdown = Math.Max(markedDrawdown, markedPeak - MarkedEquityUsd); }
    static ResearchTradeContext? Copy(ResearchTradeContext? value) => value is null ? null : value with { ParameterReferences = value.ParameterReferences.ToArray(), Coverage = value.Coverage.ToArray() };
}
