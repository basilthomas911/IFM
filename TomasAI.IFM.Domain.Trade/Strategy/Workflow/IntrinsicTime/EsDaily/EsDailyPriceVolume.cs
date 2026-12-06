using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyPriceVolumeResult(bool Qualified, double? Activity, double Efficiency,
    double? GapVolumeShare, double BaselineCoverageSeconds, long MaximumSourceNs);

/// <summary>Bounded completed-second pressure calculation matching the frozen NumPy extraction.</summary>
public static class EsDailyPriceVolume
{
    const long Second = 1_000_000_000;

    public static EsDailyPriceVolumeState Append(EsDailyPriceVolumeState? state, long endNs, double close, double volume)
    {
        if (endNs <= 0 || endNs % Second != 0 || !double.IsFinite(close) || close <= 0
            || !double.IsFinite(volume) || volume < 0 || state is { Bars.Length: 0 })
            throw new ArgumentException("ES_DAILY.PV_SOURCE_INVALID");
        var prior = state?.Bars.LastOrDefault();
        if (prior is not null && endNs <= prior.EndNs)
            throw new InvalidOperationException("ES_DAILY.PV_SOURCE_NOT_ORDERED");
        var bar = new EsDailyPressureBar(endNs, close, volume, prior is null ? 0 : Math.Abs(close - prior.Close),
            prior is null || endNs - prior.EndNs > 60 * Second ? volume : 0);
        var bars = (state?.Bars ?? []).Append(bar).ToArray();
        // Keep one preceding close for the open-left pressure window and its exact variation.
        var first = Array.FindIndex(bars, value => value.EndNs > endNs - 1830 * Second);
        bars = bars[Math.Max(0, first - 1)..];
        return new(state?.FirstSourceEndNs ?? endNs, bars);
    }

    public static EsDailyPriceVolumeResult Evaluate(EsDailyPriceVolumeState state, long signalNs, int waveDirection)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (waveDirection is not (-1 or 1) || state.Bars.Length == 0 || signalNs < state.Bars[^1].EndNs
            || state.FirstSourceEndNs <= 0 || state.FirstSourceEndNs > state.Bars[0].EndNs)
            throw new ArgumentException("ES_DAILY.PV_SIGNAL_INVALID");
        var windowStart = signalNs - 30 * Second; var baselineStart = signalNs - 1830 * Second;
        var coverage = Math.Max(0d, (windowStart - Math.Max(baselineStart, state.FirstSourceEndNs - Second)) / (double)Second);
        var window = state.Bars.Where(bar => bar.EndNs > windowStart && bar.EndNs <= signalNs).ToArray();
        var baselineVolume = state.Bars.Where(bar => bar.EndNs > baselineStart && bar.EndNs <= windowStart).Sum(bar => bar.Volume);
        var volume = window.Sum(bar => bar.Volume);
        var rate = coverage >= 900 ? baselineVolume / coverage : 0;
        double? activity = rate > 0 ? volume / 30 / rate : null;
        double? gap = volume > 0 ? window.Sum(bar => bar.GapVolume) / volume : null;
        var preceding = state.Bars.LastOrDefault(bar => bar.EndNs <= windowStart) ?? state.Bars[0];
        var variation = window.Sum(bar => bar.AbsoluteChange);
        var efficiency = variation > 0 && window.Length > 0 ? waveDirection * (window[^1].Close - preceding.Close) / variation : 0;
        var qualified = window.Length > 0 && activity.HasValue && double.IsFinite(activity.Value)
            && double.IsFinite(efficiency) && gap <= .05;
        return new(qualified, activity, efficiency, gap, coverage, state.Bars[^1].EndNs);
    }
}
