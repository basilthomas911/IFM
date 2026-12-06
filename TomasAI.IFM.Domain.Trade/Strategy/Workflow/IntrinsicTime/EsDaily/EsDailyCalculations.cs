namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyPressureInput(int WaveDirection, int TradeDirection, bool PriceVolumeQualified,
    bool HistoryQualified, double? Activity, double? Efficiency, double? FailureSeverity);
public sealed record EsDailyEligibility(bool Keep, string Reason);
public sealed record EsDailyGuardFeatures(double AtrRatio, double ReversalEfficiency, double VwapDistanceT, double RthReturnT);
public sealed record EsDailyGuardCutoffs(double AtrQ40, double EfficiencyQ40, double VwapQ80, double RthReturnQ80, double DownsideQ60);

/// <summary>Pure reference-compatible calculations. No inference model, I/O, clock or mutable state.</summary>
public static class EsDailyCalculations
{
    public static EsDailyEligibility FailureConditionedPressure(EsDailyPressureInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.WaveDirection is not (-1 or 1) || input.TradeDirection is not (-1 or 1))
            return new(true, "BaselineFallbackUnknownDirection");
        if (!input.PriceVolumeQualified) return new(true, "BaselineFallbackUnqualifiedPV");
        if (!Finite(input.Activity) || !Finite(input.Efficiency)) return new(true, "BaselineFallbackMissingPV");
        if (!input.HistoryQualified || !Finite(input.FailureSeverity)) return new(true, "BaselineFallbackMissingContext");
        if (input.FailureSeverity < .5) return new(true, "BaselineOutsideFailureState");
        if (input.Activity < 1) return new(true, "BaselineBelowRelativeActivity");
        if (input.TradeDirection == input.WaveDirection && input.Efficiency <= .10)
            return new(false, "RejectContinuationPoorWaveProgress");
        if (input.TradeDirection == -input.WaveDirection && input.Efficiency >= .50)
            return new(false, "RejectFadeStrongWavePressure");
        return new(true, "BaselinePressureCompatible");
    }

    public static decimal? MorningFraction(EsDailyGuardFeatures features, EsDailyGuardCutoffs cutoffs, double? first15Downside)
    {
        ArgumentNullException.ThrowIfNull(features); ArgumentNullException.ThrowIfNull(cutoffs);
        if (new[] { features.AtrRatio, features.ReversalEfficiency, features.VwapDistanceT, features.RthReturnT,
            cutoffs.AtrQ40, cutoffs.EfficiencyQ40, cutoffs.VwapQ80, cutoffs.RthReturnQ80, cutoffs.DownsideQ60 }.Any(x => !double.IsFinite(x))
            || first15Downside is { } downside && !double.IsFinite(downside))
            throw new ArgumentException("ES_DAILY.GUARD_NONFINITE");
        if (features.VwapDistanceT > cutoffs.VwapQ80 && features.RthReturnT > cutoffs.RthReturnQ80) return null;
        var fraction = features.AtrRatio >= cutoffs.AtrQ40 && features.ReversalEfficiency >= cutoffs.EfficiencyQ40 ? .15m : .25m;
        if (fraction == .15m && first15Downside > cutoffs.DownsideQ60) fraction = .25m;
        return fraction;
    }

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
