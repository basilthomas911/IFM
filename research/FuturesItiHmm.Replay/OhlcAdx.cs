namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record ResearchBar(long StartNs, long EndNs, decimal Open, decimal High, decimal Low, decimal Close,
    long AvailableNs, bool Valid = true, bool Complete = true, long? LastMarketEventNs = null)
{
    public void Validate()
    {
        if (StartNs < 0 || EndNs <= StartNs || AvailableNs < EndNs || Low <= 0 || High < Low
            || Open < Low || Open > High || Close < Low || Close > High
            || LastMarketEventNs is {} last && (last < StartNs || last >= EndNs))
            throw new ArgumentException("Invalid OHLC interval or availability.");
    }
}

public sealed record AdxValue(int Bars, decimal PlusDi, decimal MinusDi, decimal? Adx, decimal? Change);

/// <summary>OHLC Wilder ADX14, deliberately distinct from the production close-price/current-DX legacy indicator.</summary>
public sealed class OhlcAdx
{
    ResearchBar? prior;
    int bars, transitions, dxCount;
    decimal tr, plusDm, minusDm, dxSum;
    decimal? adx;
    public AdxValue? Current { get; private set; }

    public AdxValue Apply(ResearchBar bar, bool verifiedScheduledBreak = false)
    {
        bar.Validate();
        if (!bar.Valid || !bar.Complete) throw new ArgumentException("Only complete valid bars advance ADX.");
        if (bar.EndNs - bar.StartNs != 60_000_000_000L) throw new ArgumentException("ADX requires one-minute OHLC.");
        if (prior is not null && bar.StartNs != prior.EndNs && !verifiedScheduledBreak)
            throw new ArgumentException("Nonadjacent ADX bars require a reset, never a fabricated change.");
        bars++;
        if (prior is null) { prior = bar; return Current = new(bars, 0, 0, null, null); }
        var up = bar.High - prior.High; var down = prior.Low - bar.Low;
        var p = up > 0 && up > down ? up : 0;
        var m = down > 0 && down > up ? down : 0;
        var range = Math.Max(bar.High - bar.Low, Math.Max(Math.Abs(bar.High - prior.Close), Math.Abs(bar.Low - prior.Close)));
        transitions++;
        if (transitions <= 14) { tr += range; plusDm += p; minusDm += m; }
        else { tr = tr - tr / 14 + range; plusDm = plusDm - plusDm / 14 + p; minusDm = minusDm - minusDm / 14 + m; }
        decimal pd = 0, md = 0; decimal? change = null;
        if (transitions >= 14)
        {
            pd = tr == 0 ? 0 : 100 * plusDm / tr; md = tr == 0 ? 0 : 100 * minusDm / tr;
            var dx = pd + md == 0 ? 0 : 100 * Math.Abs(pd - md) / (pd + md);
            var previous = adx;
            if (++dxCount <= 14) { dxSum += dx; if (dxCount == 14) adx = dxSum / 14; }
            else adx = (13 * adx!.Value + dx) / 14;
            if (previous.HasValue && adx.HasValue) change = adx.Value - previous.Value;
        }
        prior = bar;
        return Current = new(bars, pd, md, adx, change);
    }
}
