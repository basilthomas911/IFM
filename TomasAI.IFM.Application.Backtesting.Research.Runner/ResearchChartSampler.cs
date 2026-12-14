using TomasAI.IFM.Application.Backtesting.Research;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Display only: preserves first/last and price/equity extrema within each observed second.
/// Exact metrics and strategy processing do not consume this reduced series.</summary>
public sealed class ResearchChartSampler(int maximumPoints, decimal initialCapitalUsd = 50000)
{
    readonly List<ResearchPricePoint> prices = [];
    readonly List<ResearchEquityPoint> equities = [];
    readonly record struct Sample(long Ns, long Ordinal, decimal Price, string Contract, decimal Closed, decimal Marked, decimal Drawdown);
    Sample first, last, lowPrice, highPrice, lowEquity, highEquity;
    bool active;
    public void Observe(long ns, long ordinal, decimal price, string contract, decimal closed, decimal marked, decimal drawdown)
    {
        if (active && (ordinal <= last.Ordinal || ns < last.Ns)) throw new InvalidDataException("RESEARCH.CHART_ORDER_INVALID");
        if (active && ns / ResearchIndicators.Second != first.Ns / ResearchIndicators.Second) Flush();
        var next = new Sample(ns, ordinal, price, contract, closed, marked, drawdown);
        if (!active) { first = lowPrice = highPrice = lowEquity = highEquity = next; active = true; }
        if (price < lowPrice.Price) lowPrice = next;
        if (price > highPrice.Price) highPrice = next;
        if (marked < lowEquity.Marked) lowEquity = next;
        if (marked > highEquity.Marked) highEquity = next;
        last = next;
    }
    Sample[] PriceBucket() => new[] { first, lowPrice, highPrice, last }.DistinctBy(x => x.Ordinal).OrderBy(x => x.Ordinal).ToArray();
    Sample[] EquityBucket() => new[] { first, lowEquity, highEquity, last }.DistinctBy(x => x.Ordinal).OrderBy(x => x.Ordinal).ToArray();
    void Flush()
    {
        foreach (var s in PriceBucket()) prices.Add(new(s.Ns, s.Price, s.Contract));
        foreach (var s in EquityBucket()) equities.Add(Equity(s));
        Compact(prices, p => p.Price); Compact(equities, p => p.MarkedEquityUsd);
        active = false;
    }
    public (ResearchPricePoint[] Prices, ResearchEquityPoint[] Equities) Capture()
    {
        var p = new List<ResearchPricePoint>(prices); var e = new List<ResearchEquityPoint>(equities);
        if (active)
        {
            p.AddRange(PriceBucket().Select(s => new ResearchPricePoint(s.Ns, s.Price, s.Contract)));
            e.AddRange(EquityBucket().Select(Equity));
        }
        Compact(p, x => x.Price); Compact(e, x => x.MarkedEquityUsd);
        return (p.ToArray(), e.ToArray());
    }
    ResearchEquityPoint Equity(Sample s) => new(s.Ns, s.Closed, s.Marked, s.Drawdown)
    { ClosedPnlUsd = s.Closed - initialCapitalUsd, MarkedPnlUsd = s.Marked - initialCapitalUsd };
    void Compact<T>(List<T> points, Func<T, decimal> value)
    {
        if (points.Count <= maximumPoints) return;
        var reduced = new List<T> { points[0] };
        for (var i = 1; i < points.Count - 1; i += 4)
        {
            var end = Math.Min(i + 4, points.Count - 1); var min = i; var max = i;
            for (var j = i + 1; j < end; j++) { if (value(points[j]) < value(points[min])) min = j; if (value(points[j]) > value(points[max])) max = j; }
            reduced.Add(points[Math.Min(min, max)]);
            if (min != max) reduced.Add(points[Math.Max(min, max)]);
        }
        reduced.Add(points[^1]); points.Clear(); points.AddRange(reduced);
    }
}
