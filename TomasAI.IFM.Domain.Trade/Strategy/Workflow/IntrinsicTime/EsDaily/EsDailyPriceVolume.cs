using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyPriceVolumeResult(bool Qualified, double? Activity, double Efficiency,
    double? GapVolumeShare, double BaselineCoverageSeconds, long MaximumSourceNs);

/// <summary>Bounded completed-second pressure calculation matching the frozen NumPy extraction.</summary>
public static class EsDailyPriceVolume
{
    const long Second = 1_000_000_000;
    sealed class WindowCache{public readonly object Gate=new();public long Bucket=long.MinValue;public EsDailyPressureWindowFacts? Template;}
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EsDailyPriceVolumeState,WindowCache> windows=new();

    public static EsDailyPriceVolumeState Append(EsDailyPriceVolumeState? state, long endNs, double close, double volume)
    {
        if (endNs <= 0 || endNs % Second != 0 || !double.IsFinite(close) || close <= 0
            || !double.IsFinite(volume) || volume < 0 || state is { Bars.Length: 0 })
            throw new ArgumentException("ES_DAILY.PV_SOURCE_INVALID");
        var oldBars = state?.Bars ?? [];
        var prior = oldBars.Length==0 ? null : oldBars[^1];
        if (prior is not null && endNs <= prior.EndNs)
            throw new InvalidOperationException("ES_DAILY.PV_SOURCE_NOT_ORDERED");
        var bar = new EsDailyPressureBar(endNs, close, volume, prior is null ? 0 : Math.Abs(close - prior.Close),
            prior is null || endNs - prior.EndNs > 60 * Second ? volume : 0);
        // Preserve the same open-left window plus one preceding close with one final immutable copy.
        var cutoff=endNs-1830*Second;var first=0;
        while(first<oldBars.Length&&oldBars[first].EndNs<=cutoff)first++;
        var start=Math.Max(0,first-1);var retained=oldBars.Length-start;
        var bars=new EsDailyPressureBar[retained+1];
        Array.Copy(oldBars,start,bars,0,retained);bars[retained]=bar;
        return new(state?.FirstSourceEndNs ?? endNs, bars);
    }

    public static EsDailyPriceVolumeResult Evaluate(EsDailyPriceVolumeState state, long signalNs, int waveDirection)
    {
        ArgumentNullException.ThrowIfNull(state);
        if(waveDirection is not (-1 or 1))throw new ArgumentException("ES_DAILY.PV_SIGNAL_INVALID");
        return Evaluate(Measure(state,signalNs),waveDirection);
    }

    /// <summary>Facts-only window extraction, cached by immutable owner state and source-second bucket.
    /// Original ascending sums are preserved; source-time coverage is calculated for every exact signal.</summary>
    public static EsDailyPressureWindowFacts Measure(EsDailyPriceVolumeState state,long signalNs)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Bars.Length == 0 || signalNs < state.Bars[^1].EndNs
            || state.FirstSourceEndNs <= 0 || state.FirstSourceEndNs > state.Bars[0].EndNs)
            throw new ArgumentException("ES_DAILY.PV_SIGNAL_INVALID");
        var windowStart = signalNs - 30 * Second; var baselineStart = signalNs - 1830 * Second;
        var coverage = Math.Max(0d, (windowStart - Math.Max(baselineStart, state.FirstSourceEndNs - Second)) / (double)Second);
        var cache=windows.GetValue(state,_=>new());var bucket=signalNs/Second;
        lock(cache.Gate){
            if(cache.Template is null||cache.Bucket!=bucket){
                var window=state.Bars.Where(bar=>bar.EndNs>windowStart&&bar.EndNs<=signalNs).ToArray();
                var baselineVolume=state.Bars.Where(bar=>bar.EndNs>baselineStart&&bar.EndNs<=windowStart).Sum(bar=>bar.Volume);
                var volume=window.Sum(bar=>bar.Volume);var gapVolume=window.Sum(bar=>bar.GapVolume);
                var preceding=state.Bars.LastOrDefault(bar=>bar.EndNs<=windowStart)??state.Bars[0];var variation=window.Sum(bar=>bar.AbsoluteChange);
                cache.Template=new(signalNs,state.FirstSourceEndNs,state.Bars[^1].EndNs,window.Length,volume,baselineVolume,gapVolume,variation,preceding.Close,window.Length>0?window[^1].Close:null,coverage);cache.Bucket=bucket;
            }
            return cache.Template with{SignalNs=signalNs,BaselineCoverageSeconds=coverage};
        }
    }
    public static EsDailyPriceVolumeResult Evaluate(EsDailyPressureWindowFacts facts,int waveDirection)
    {
        ArgumentNullException.ThrowIfNull(facts);if(waveDirection is not (-1 or 1))throw new ArgumentException("ES_DAILY.PV_SIGNAL_INVALID");
        var rate=facts.BaselineCoverageSeconds>=900?facts.BaselineVolume/facts.BaselineCoverageSeconds:0;
        double? activity=rate>0?facts.RecentVolume/30/rate:null;double? gap=facts.RecentVolume>0?facts.RecentGapVolume/facts.RecentVolume:null;
        var efficiency=facts.Variation>0&&facts.RecentCount>0?waveDirection*(facts.LastClose!.Value-facts.PrecedingClose)/facts.Variation:0;
        var qualified = facts.RecentCount > 0 && activity.HasValue && double.IsFinite(activity.Value)
            && double.IsFinite(efficiency) && gap <= .05;
        return new(qualified,activity,efficiency,gap,facts.BaselineCoverageSeconds,facts.MaximumSourceNs);
    }
}
