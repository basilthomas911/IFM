using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;

/// <summary>
/// Pure transition evaluator shared by the realtime pre-filter and durable ITI
/// command actor. Each direction change sets the trend's threshold. Recurring
/// signals require one band of movement. Both directions retain their DC anchors
/// until overshoot before publishing structural extreme/reversal updates.
/// </summary>
public sealed class FuturesItiSignalCompute
{
    internal const double DefaultBandPercentage = 0.20;
    const double DailyUpTrendThreshold = 10.0;
    const double DailyDownTrendThreshold = 10.0;
    const double NonDailyUpTrendBaseline = 5.0;
    const double FuturesPriceTick = 0.25;

    readonly GenerateFuturesItiSignalCommand _command;
    readonly FuturesItiSignalV2ReadModel? _current;
    readonly double? _candidateThreshold;

    FuturesItiSignalCompute(
        GenerateFuturesItiSignalCommand command,
        FuturesItiSignalV2ReadModel? current, double? candidateThreshold = null)
    {
        _command = command ?? throw new ArgumentNullException(nameof(command));
        _current = current;
        _candidateThreshold = candidateThreshold;
    }

    public static bool Create(
        GenerateFuturesItiSignalCommand command,
        FuturesItiSignalV2ReadModel? currentFuturesItiSignal,
        out FuturesItiSignalCompute model)
    {
        model = new FuturesItiSignalCompute(command, currentFuturesItiSignal);
        return true;
    }

    /// <summary>
    /// Evaluates a tick against an optional last durable signal. This overload is
    /// used by the realtime actor so ticks inside the active band remain hot-only.
    /// </summary>
    internal static bool TryCompute(
        GenerateFuturesItiSignalCommand command,
        FuturesItiSignalV2ReadModel? current,
        out FuturesItiSignalV2ReadModel signal)
        => new FuturesItiSignalCompute(command, current).TryCompute(out signal);

    /// <summary>Runs the native transition rules for an explicitly owned candidate stream, without fabricating ATR evidence.</summary>
    public static bool TryComputeCandidate(string contract, DateOnly valueDate, DateTime atUtc, double price,
        double threshold, FuturesItiSignalV2ReadModel? current, out FuturesItiSignalV2ReadModel signal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contract);
        if (atUtc.Kind != DateTimeKind.Utc || valueDate == default || !double.IsFinite(price) || price <= 0
            || price % FuturesPriceTick != 0 || !double.IsFinite(threshold) || threshold <= 0
            || current is not null && (current.ContractId != contract || current.ValueDate != valueDate
                || current.TimePeriod != TimeFrameType.Daily || current.IntrinsicTime > atUtc))
            throw new ArgumentException("ITI.CANDIDATE.INVALID_INPUT");
        return new FuturesItiSignalCompute(new(contract, valueDate, TimeFrameType.Daily, atUtc, price, 0),
            current, threshold).TryCompute(out signal);
    }

    /// <summary>Finds the first native extension on the ES price grid without changing the current detector.</summary>
    public static decimal? ProjectCandidateExtension(FuturesItiSignalV2ReadModel current, DateTime atUtc, decimal price)
    {
        ArgumentNullException.ThrowIfNull(current);
        var sign = current.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1;
        var dc = (decimal)current.TrendPrice; var threshold = (decimal)current.Threshold;
        if (threshold <= 0 || price <= 0) throw new ArgumentException("ITI.CANDIDATE.INVALID_GEOMETRY");
        var extreme = (decimal)current.TrendExtreme;
        var boundary = sign > 0 ? Math.Max(price, Math.Max(dc + threshold, extreme + .20m * threshold))
            : Math.Min(price, Math.Min(dc - threshold, extreme - .20m * threshold));
        var target = sign > 0 ? decimal.Ceiling(boundary / .25m) * .25m : decimal.Floor(boundary / .25m) * .25m;
        for (var n = 0; n < 10000; n++, target += sign * .25m)
        {
            if (target <= 0) return null;
            if (TryComputeCandidate(current.ContractId, current.ValueDate, atUtc, (double)target, current.Threshold,
                current, out var next) && next.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended) return target;
        }
        return null;
    }

    internal bool TryCompute(out FuturesItiSignalV2ReadModel signal)
    {
        if (!double.IsFinite(_command.VixFuturesPrice) || _command.VixFuturesPrice < 0
            || _command.VixFuturesPrice == 0 && !(_candidateThreshold.HasValue || _command.TimePeriod == TimeFrameType.Daily && _command.RequireDailyAtr))
        { signal = default!; return false; }
        if (_candidateThreshold is null && _command.TimePeriod == TimeFrameType.Daily && _command.RequireDailyAtr && _command.DailyAtr?.IsUsableAt(_command.ContractId, _command.Timestamp) != true
            && (!IsCurrentFrame() || _current!.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend
                && _command.FuturesPrice <= _current.DownTrendTrigger || IsCurrentFrame()
                && _current!.IntrinsicTimeTrend == IntrinsicTimeTrendType.DownTrend && _command.FuturesPrice >= _current.UpTrendTrigger))
        { signal = default!; return false; }
        if (!IsCurrentFrame())
        {
            signal = Enrich(CreateStartOfTimeFrameSignal());
            return true;
        }

        var current = _current!;
        var price = _command.FuturesPrice;
        var bandSize = CurrentBandSize(current);

        if (current.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend)
        {
            if (price <= current.DownTrendTrigger)
            {
                signal = Enrich(CreateDirectionChangedSignal(IntrinsicTimeTrendType.DownTrend));
                return true;
            }

            var isOvershoot = IsOvershoot(CalculateBandLevel(price - current.TrendPrice, current.Threshold));
            if (isOvershoot && price >= current.TrendExtreme + bandSize)
                signal = Enrich(CreateExtremeChangedSignal());
            else if (isOvershoot && price <= current.TrendReversal - bandSize)
                signal = Enrich(CreateReversalChangedSignal());
            else if (_command.TimePeriod == TimeFrameType.Daily && HasMovedOneBand(current, price, bandSize))
                signal = Enrich(CreateTrendingSignal());
            else
            {
                signal = default!;
                return false;
            }
        }
        else
        {
            var isOvershoot = IsOvershoot(CalculateBandLevel(current.TrendPrice - price, current.Threshold));
            if (price >= current.UpTrendTrigger)
                signal = Enrich(CreateDirectionChangedSignal(IntrinsicTimeTrendType.UpTrend));
            else if (isOvershoot && price <= current.TrendExtreme - bandSize)
                signal = Enrich(CreateExtremeChangedSignal());
            else if (isOvershoot && price >= current.TrendReversal + bandSize)
                signal = Enrich(CreateReversalChangedSignal());
            else if (_command.TimePeriod == TimeFrameType.Daily && HasMovedOneBand(current, price, bandSize))
                signal = Enrich(CreateTrendingSignal());
            else
            {
                signal = default!;
                return false;
            }
        }

        return true;
    }

    bool IsCurrentFrame()
        => _current is not null
            && StringComparer.Ordinal.Equals(_current.ContractId, _command.ContractId)
            && _current.TimePeriod == _command.TimePeriod
            && EffectiveFrameStart(_current) == _command.TimeFrameStartValueDate;

    static DateOnly EffectiveFrameStart(FuturesItiSignalV2ReadModel signal)
        => signal.TimeFrameStartValueDate == default
            ? signal.ValueDate
            : signal.TimeFrameStartValueDate;

    static double CurrentBandSize(FuturesItiSignalV2ReadModel signal)
    {
        if (signal.BandSize > 0)
            return signal.BandSize;
        if (signal.Threshold > 0)
            return signal.Threshold * DefaultBandPercentage;
        return FuturesPriceTick * DefaultBandPercentage;
    }
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S1244", Justification = "Exact equality is required for persisted observation deduplication, exact contract strikes and defined zero/uninitialized sentinels; an epsilon would change these decisions.")] 
    static bool HasMovedOneBand(
        FuturesItiSignalV2ReadModel current,
        double price,
        double bandSize)
    {
        var anchor = current.BandAnchorPrice == 0
            ? current.IntrinsicPrice
            : current.BandAnchorPrice;
        return Math.Abs(price - anchor) >= bandSize;
    }

    FuturesItiSignalV2ReadModel CreateStartOfTimeFrameSignal()
        => CreateBaseSignal(
            groupId: 0,
            trend: IntrinsicTimeTrendType.UpTrend,
            mode: IntrinsicTimeModeType.TrendDirectionChanged,
            trendPrice: _command.FuturesPrice,
            trendExtreme: _command.FuturesPrice,
            trendReversal: _command.FuturesPrice,
            tradeState: IntrinsicTimeTradeState.Ready);

    FuturesItiSignalV2ReadModel CreateDirectionChangedSignal(
        IntrinsicTimeTrendType nextTrend)
        => CreateBaseSignal(
            groupId: _current!.IntrinsicTimeGroupId + 1,
            trend: nextTrend,
            mode: IntrinsicTimeModeType.TrendDirectionChanged,
            trendPrice: _command.FuturesPrice,
            trendExtreme: _command.FuturesPrice,
            trendReversal: _command.FuturesPrice,
            tradeState: _current.TradeState);

    FuturesItiSignalV2ReadModel CreateExtremeChangedSignal()
        => CreateBaseSignal(
            groupId: _current!.IntrinsicTimeGroupId,
            trend: _current.IntrinsicTimeTrend,
            mode: IntrinsicTimeModeType.TrendExtremeChanged,
            trendPrice: _current.TrendPrice,
            trendExtreme: _command.FuturesPrice,
            trendReversal: _command.FuturesPrice,
            tradeState: _current.TradeState);

    FuturesItiSignalV2ReadModel CreateReversalChangedSignal()
        => CreateBaseSignal(
            groupId: _current!.IntrinsicTimeGroupId,
            trend: _current.IntrinsicTimeTrend,
            mode: IntrinsicTimeModeType.TrendReversalChanged,
            trendPrice: _current.TrendPrice,
            trendExtreme: _current.TrendExtreme,
            trendReversal: _command.FuturesPrice,
            tradeState: _current.TradeState);

    // Daily publishes band-qualified Trending; longer timeframes retain their structural-only cadence.
    FuturesItiSignalV2ReadModel CreateTrendingSignal()
        => CreateBaseSignal(
            groupId: _current!.IntrinsicTimeGroupId,
            trend: _current.IntrinsicTimeTrend,
            mode: IntrinsicTimeModeType.Trending,
            trendPrice: _current.TrendPrice,
            trendExtreme: _current.TrendExtreme,
            trendReversal: _current.TrendReversal,
            tradeState: _current.TradeState == IntrinsicTimeTradeState.Closed
                ? IntrinsicTimeTradeState.Ready
                : _current.TradeState);


    FuturesItiSignalV2ReadModel CreateBaseSignal(
        int groupId,
        IntrinsicTimeTrendType trend,
        IntrinsicTimeModeType mode,
        double trendPrice,
        double trendExtreme,
        double trendReversal,
        IntrinsicTimeTradeState tradeState)
        => new(
            contractId: _command.ContractId,
            valueDate: _command.ValueDate,
            timePeriod: _command.TimePeriod,
            sequenceId: 0,
            intrinsicTime: _command.Timestamp,
            intrinsicTimeGroupId: groupId,
            intrinsicTimeLength: _current is null
                ? 0
                : Math.Max(0, (_command.Timestamp - _current.IntrinsicTime).TotalSeconds),
            intrinsicPrice: _command.FuturesPrice,
            intrinsicTimeTrend: trend,
            intrinsicTimeMode: mode,
            trendPrice: trendPrice,
            trendExtreme: trendExtreme,
            trendReversal: trendReversal,
            trendDelta: trendExtreme - _command.FuturesPrice,
            targetDelta: 0,
            lambda: 0,
            tradingDays: DefaultTradingDays(_command.TimePeriod),
            threshold: 0,
            upTrendTrigger: _current?.UpTrendTrigger ?? _command.FuturesPrice,
            downTrendTrigger: _current?.DownTrendTrigger ?? _command.FuturesPrice,
            tradeState: tradeState,
            timeFrameStartValueDate: _command.TimeFrameStartValueDate,
            bandAnchorPrice: _command.FuturesPrice,
            bandPercentage: DefaultBandPercentage,
            bandSize: 0,
            trendVelocity: _current is { } previous
                && previous.TimePeriod == _command.TimePeriod
                && StringComparer.Ordinal.Equals(previous.ContractId, _command.ContractId)
                    ? previous.ElapsedMillisecondsTo(_command.Timestamp)
                    : null);

    FuturesItiSignalV2ReadModel Enrich(FuturesItiSignalV2ReadModel signal)
    {
        var lambda = _command.VixFuturesPrice > 0 ? CalculateLambda(_command.VixFuturesPrice) : 0;
        var threshold = signal.IntrinsicTimeMode == IntrinsicTimeModeType.TrendDirectionChanged
            ? _candidateThreshold ?? (signal.TimePeriod == TimeFrameType.Daily && _command.DailyAtr is { } atr && atr.IsUsableAt(_command.ContractId, _command.Timestamp) ? atr.Value : CalculateDirectionThreshold(signal, lambda))
            : _current!.Threshold;
        var upTrendTrigger = signal.UpTrendTrigger;
        var downTrendTrigger = signal.DownTrendTrigger;

        if (signal.IntrinsicTimeMode is IntrinsicTimeModeType.TrendDirectionChanged
            or IntrinsicTimeModeType.TrendExtremeChanged)
        {
            if (signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend)
            {
                upTrendTrigger = _command.FuturesPrice;
                downTrendTrigger = _command.FuturesPrice - threshold;
            }
            else
            {
                upTrendTrigger = _command.FuturesPrice + threshold;
                downTrendTrigger = _command.FuturesPrice;
            }
        }

        var bandLevel = CalculateBandLevel(signal, threshold);
        return signal with
        {
            IntrinsicTimeMode = ClassifyMode(signal.IntrinsicTimeMode, bandLevel),
            Lambda = lambda,
            Threshold = threshold,
            DailyAtr = signal.TimePeriod == TimeFrameType.Daily
                ? signal.IntrinsicTimeMode == IntrinsicTimeModeType.TrendDirectionChanged ? _command.DailyAtr : _current?.DailyAtr : null,
            BandLevel = bandLevel,
            ReversalLevel = CalculateReversalLevel(signal),
            BandAnchorPrice = _command.FuturesPrice,
            BandPercentage = DefaultBandPercentage,
            BandSize = threshold * DefaultBandPercentage,
            UpTrendTrigger = upTrendTrigger,
            DownTrendTrigger = downTrendTrigger
        };
    }

    /// <summary>Classifies the enriched structural result without changing its anchors or trailing triggers.</summary>
    internal static IntrinsicTimeModeType ClassifyMode(IntrinsicTimeModeType structuralMode, double bandLevel)
        => IsOvershoot(bandLevel)
            ? structuralMode switch
            {
                IntrinsicTimeModeType.TrendExtremeChanged => IntrinsicTimeModeType.TrendOvershootExtended,
                IntrinsicTimeModeType.TrendReversalChanged => IntrinsicTimeModeType.TrendOvershootReversal,
                _ => structuralMode
            }
            : structuralMode;

    static bool IsOvershoot(double bandLevel) => double.IsFinite(bandLevel) && bandLevel > 1.0;

    /// <summary>
    /// Calculates signed directional progress from the trend's direction-change price as a multiple of the full threshold.
    /// </summary>
    internal static double CalculateBandLevel(
        FuturesItiSignalV2ReadModel signal,
        double threshold)
    {
        var directionalMovement = signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend
            ? signal.IntrinsicPrice - signal.TrendPrice
            : signal.TrendPrice - signal.IntrinsicPrice;
        return CalculateBandLevel(directionalMovement, threshold);
    }

    static double CalculateBandLevel(double directionalMovement, double threshold)
        => threshold > 0 && double.IsFinite(threshold) ? directionalMovement / threshold : 0;

    /// <summary>
    /// Calculates the proportion of the established trend excursion that has been retraced from its extreme.
    /// </summary>
    internal static double CalculateReversalLevel(FuturesItiSignalV2ReadModel signal)
    {
        var trendExcursion = signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend
            ? signal.TrendExtreme - signal.TrendPrice
            : signal.TrendPrice - signal.TrendExtreme;
        if (trendExcursion <= 0 || double.IsNaN(trendExcursion) || double.IsInfinity(trendExcursion))
            return 0;

        var retracement = signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend
            ? signal.TrendExtreme - signal.IntrinsicPrice
            : signal.IntrinsicPrice - signal.TrendExtreme;
        return Math.Max(0, retracement / trendExcursion);
    }

    static double CalculateLambda(
        double vixFuturesPrice,
        double baselineVix = 15.7,
        double baseLambdaFactor = 0.002)
    {
        var normalizedVolatility = vixFuturesPrice / baselineVix;
        var volatilityFactor = normalizedVolatility > 1
            ? Math.Sqrt(normalizedVolatility)
            : normalizedVolatility;
        var minimumLambda = (2.0 / Math.PI) * baseLambdaFactor;
        return Math.Max(minimumLambda, baseLambdaFactor * volatilityFactor);
    }

    /// <summary>
    /// Sets fixed 10-point Daily thresholds. Other timeframes retain their calibrated
    /// uptrend baseline and direction-adjusted volatility formulas.
    /// </summary>
    /// <param name="signal">The signal containing the current trend, price, and trading days.</param>
    /// <param name="lambda">The volatility adjustment used in the base threshold.</param>
    /// <returns>The direction-adjusted threshold used for reversal triggers and publication bands.</returns>
    static double CalculateDirectionThreshold(
        FuturesItiSignalV2ReadModel signal,
        double lambda)
    {
        if (signal.TimePeriod == TimeFrameType.Daily)
        {
            // Previous Daily downtrend formula: CalculateBaseThreshold(signal.IntrinsicPrice * lambda, signal.TradingDays) * 1.15.
            return signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend
                ? DailyUpTrendThreshold
                : DailyDownTrendThreshold;
        }

        var volatilityPoints = signal.IntrinsicPrice * lambda;
        var baseThreshold = CalculateBaseThreshold(volatilityPoints, signal.TradingDays);
        return signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.DownTrend
            ? baseThreshold * 1.15
            : NonDailyUpTrendBaseline * baseThreshold / CalculateBaseThreshold(volatilityPoints, DefaultTradingDays(TimeFrameType.Daily));
    }

    static double CalculateBaseThreshold(double volatilityPoints, int tradingDays)
        => volatilityPoints + Math.Sqrt(tradingDays) * (FuturesPriceTick * tradingDays);

    static int DefaultTradingDays(TimeFrameType timePeriod)
        => timePeriod switch
        {
            TimeFrameType.Daily => 1,
            TimeFrameType.Weekly => 20,
            TimeFrameType.Monthly => 60,
            _ => throw new ArgumentOutOfRangeException(
                nameof(timePeriod),
                $"Unsupported ITI time period: {timePeriod}")
        };
}
