namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyPressureInput(int WaveDirection, int TradeDirection, bool PriceVolumeQualified,
    bool HistoryQualified, double? Activity, double? Efficiency, double? FailureSeverity);
public sealed record EsDailyEligibility(bool Keep, string Reason);
public sealed record EsDailyGuardFeatures(double AtrRatio, double ReversalEfficiency, double VwapDistanceT, double RthReturnT);
public sealed record EsDailyGuardCutoffs(double AtrQ40, double EfficiencyQ40, double VwapQ80, double RthReturnQ80, double DownsideQ60);

/// <summary>Pure reference-compatible calculations. No inference model, I/O, clock or mutable state.</summary>
public static class EsDailyCalculations
{
    /// <summary>Original ES trail rounding, including its existing binary64 epsilon and operation order.</summary>
    public static decimal ExecutableTrailDistance(double threshold) => (decimal)(Math.Ceiling((threshold - 1e-10) * 4) / 4);
    /// <summary>Legacy Morning Bull logical entry cap: strict next quarter-point above DC+T, with the original binary64 epsilon/order.</summary>
    public static decimal MorningBullLogicalEntryCap(decimal dcPrice,double threshold) => (decimal)((Math.Floor(((double)dcPrice + threshold) * 4 + 1e-8) + 1) / 4);
    public static EsDailyEligibility FailureConditionedPressure(EsDailyPressureInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.WaveDirection is not (-1 or 1) || input.TradeDirection is not (-1 or 1))
            return new(true, "BaselineFallbackUnknownDirection");
        if (!input.PriceVolumeQualified) return new(true, "BaselineFallbackUnqualifiedPV");
        if (!Finite(input.Activity) || !Finite(input.Efficiency)) return new(true, "BaselineFallbackMissingPV");
        if (!input.HistoryQualified || !Finite(input.FailureSeverity)) return new(true, "BaselineFallbackMissingContext");
        if (!PressureFailureState(input.FailureSeverity!.Value)) return new(true, "BaselineOutsideFailureState");
        if (!PressureRelativeActivity(input.Activity!.Value)) return new(true, "BaselineBelowRelativeActivity");
        return PressureEfficiency(input.WaveDirection,input.TradeDirection,input.Efficiency!.Value);
    }

    public static decimal? MorningFraction(EsDailyGuardFeatures features, EsDailyGuardCutoffs cutoffs, double? first15Downside)
    {
        ArgumentNullException.ThrowIfNull(features); ArgumentNullException.ThrowIfNull(cutoffs);
        if (new[] { features.AtrRatio, features.ReversalEfficiency, features.VwapDistanceT, features.RthReturnT,
            cutoffs.AtrQ40, cutoffs.EfficiencyQ40, cutoffs.VwapQ80, cutoffs.RthReturnQ80, cutoffs.DownsideQ60 }.Any(x => !double.IsFinite(x))
            || first15Downside is { } downside && !double.IsFinite(downside))
            throw new ArgumentException("ES_DAILY.GUARD_NONFINITE");
        if (MorningOverextended(features.VwapDistanceT,features.RthReturnT,cutoffs.VwapQ80,cutoffs.RthReturnQ80)) return null;
        var fraction=MorningBaseFraction(features.AtrRatio,features.ReversalEfficiency,cutoffs.AtrQ40,cutoffs.EfficiencyQ40);
        return first15Downside is {} downsideValue?MorningDownsideFraction(fraction,downsideValue,cutoffs.DownsideQ60):fraction;
    }

    // Shared ordered rule phases. Snapshot callers load only their active phase's facts; the legacy
    // full-input helpers above retain their original validation/fallback contract and operation order.
    public static bool MorningStrictQ80Excess(double value,double cutoff)=>value>cutoff;
    public static bool MorningQ40Qualifies(double value,double cutoff)=>value>=cutoff;
    public static bool MorningOverextended(double vwap,double rthReturn,double vwapQ80,double returnQ80)=>MorningStrictQ80Excess(vwap,vwapQ80)&&MorningStrictQ80Excess(rthReturn,returnQ80);
    public static decimal MorningBaseFraction(double atr,double efficiency,double atrQ40,double efficiencyQ40)=>MorningQ40Qualifies(atr,atrQ40)&&MorningQ40Qualifies(efficiency,efficiencyQ40)?.15m:.25m;
    public static decimal MorningDownsideFraction(decimal fraction,double downside,double downsideQ60)=>fraction==.15m&&downside>downsideQ60?.25m:fraction;
    public static bool PressureFailureState(double severity)=>severity>=.5;
    public static bool PressureRelativeActivity(double activity)=>activity>=1;
    public static EsDailyEligibility PressureEfficiency(int waveDirection,int tradeDirection,double efficiency)=>
        tradeDirection==waveDirection&&efficiency<=.10?new(false,"RejectContinuationPoorWaveProgress"):
        tradeDirection==-waveDirection&&efficiency>=.50?new(false,"RejectFadeStrongWavePressure"):new(true,"BaselinePressureCompatible");

    /// <summary>NumPy linear quantile, including its stable high-side interpolation and exact ties.</summary>
    public static double LinearQuantile(IEnumerable<double> values, double quantile)
    {
        ArgumentNullException.ThrowIfNull(values);
        var sorted = values.Order().ToArray();
        if (!double.IsFinite(quantile) || quantile < 0 || quantile > 1 || sorted.Length == 0 || sorted.Any(x => !double.IsFinite(x)))
            throw new ArgumentException("ES_DAILY.QUANTILE_INPUT_INVALID");
        var index = (sorted.Length - 1) * quantile;
        var lower = (int)Math.Floor(index); var upper = Math.Min(lower + 1, sorted.Length - 1); var weight = index - lower;
        var difference = sorted[upper] - sorted[lower];
        return weight < .5 ? sorted[lower] + difference * weight : sorted[upper] - difference * (1 - weight);
    }

    static bool Finite(double? value) => value.HasValue && double.IsFinite(value.Value);
}

