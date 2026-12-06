namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

public sealed record EsMorningSourceTrade(Guid SourceId, long Sequence, long EventNs, decimal Price, long Size);
public sealed record EsMorningVwapPoint(long EventNs, double Value);
public sealed record EsMorningPath(long DcNs, double DcPrice, double Previous, double High, double Low,
    double Variation, double Pullback);
public sealed record EsMorningFeatureSnapshot(string Contract, DateOnly SessionDate, EsMorningSourceTrade? Last,
    double PriceVolume, long Volume, EsMorningVwapPoint? First, EsMorningVwapPoint? Lag,
    EsMorningVwapPoint[] History, EsMorningPath? Path, bool RthPrefixVerified = false);

/// <summary>Causal raw-trade path and RTH VWAP state. Its snapshot belongs in the owner's durable source transaction.</summary>
public sealed class EsMorningFeatures
{
    const long FiveMinutesNs = 300_000_000_000L;
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    readonly string contract;
    readonly DateOnly sessionDate;
    readonly Queue<EsMorningVwapPoint> history;
    EsMorningSourceTrade? last;
    double priceVolume;
    long volume;
    EsMorningVwapPoint? first, lag;
    EsMorningPath? path;
    bool rthPrefixVerified;

    public EsMorningFeatures(string contract, DateOnly sessionDate)
        : this(new(contract, sessionDate, null, 0, 0, null, null, [], null)) { }

    public EsMorningFeatures(EsMorningFeatureSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(state.Contract);
        if (state.SessionDate == default || state.Volume < 0 || !double.IsFinite(state.PriceVolume)
            || state.PriceVolume < 0 || state.History.Length > 1_000_000)
            throw new InvalidDataException("FEATURE.SNAPSHOT_INVALID");
        contract = state.Contract; sessionDate = state.SessionDate; last = state.Last;
        priceVolume = state.PriceVolume; volume = state.Volume; first = state.First; lag = state.Lag; path = state.Path;
        rthPrefixVerified = state.RthPrefixVerified;
        history = new(state.History);
        if (state.History.Any(p => !double.IsFinite(p.Value) || p.Value <= 0)
            || state.History.Zip(state.History.Skip(1)).Any(p => p.First.EventNs > p.Second.EventNs))
            throw new InvalidDataException("FEATURE.HISTORY_INVALID");
        if (volume > 0 && (first is null || last is null || history.Count == 0)
            || volume == 0 && (first is not null || history.Count != 0)
            || path is { } p && (last is null || p.DcNs > last.EventNs || p.Variation < 0 || p.Pullback < 0
                || p.Low <= 0 || p.High < p.Low || p.DcPrice < p.Low || p.DcPrice > p.High
                || new[] { p.DcPrice, p.Previous, p.High, p.Low, p.Variation, p.Pullback }.Any(v => !double.IsFinite(v))))
            throw new InvalidDataException("FEATURE.SNAPSHOT_INCONSISTENT");
    }

    public EsMorningFeatureSnapshot Snapshot() => new(contract, sessionDate, last, priceVolume, volume,
        first, lag, history.ToArray(), path, rthPrefixVerified);

    public bool Advance(EsMorningSourceTrade trade)
    {
        ArgumentNullException.ThrowIfNull(trade);
        if (last == trade) return false;
        if (trade.SourceId == Guid.Empty || trade.Sequence < 1 || trade.Price <= 0 || trade.Price % .25m != 0
            || trade.Size <= 0 || trade.EventNs <= 0
            || last is not null && (trade.Sequence != last.Sequence + 1 || trade.EventNs < last.EventNs))
            throw new InvalidDataException("FEATURE.SOURCE_GAP_OR_INVALID_TRADE");
        var at = DateTime.UnixEpoch.AddTicks(trade.EventNs / 100);
        var local = TimeZoneInfo.ConvertTimeFromUtc(at, Eastern);
        if (last is null && (DateOnly.FromDateTime(local) < sessionDate
            || DateOnly.FromDateTime(local) == sessionDate && local.TimeOfDay <= TimeSpan.FromHours(9.5)))
            rthPrefixVerified = true;
        // The value date's overnight history can arrive before RTH; it never contributes to RTH VWAP.
        if (DateOnly.FromDateTime(local) != sessionDate || local.TimeOfDay < TimeSpan.FromHours(9.5))
        {
            if (first is not null) throw new InvalidDataException("FEATURE.SESSION_CHANGED");
            last = trade;return true;
        }
        if (history.Count >= 1_000_000) throw new InvalidDataException("FEATURE.HISTORY_CAPACITY");
        var nextVolume = checked(volume + trade.Size);
        var nextPriceVolume = priceVolume + (double)trade.Price * trade.Size;
        if (!double.IsFinite(nextPriceVolume)) throw new InvalidDataException("FEATURE.VWAP_OVERFLOW");
        var point = new EsMorningVwapPoint(trade.EventNs, nextPriceVolume / nextVolume);
        first ??= point;
        while (history.TryPeek(out var old) && old.EventNs <= trade.EventNs - FiveMinutesNs) lag = history.Dequeue();
        history.Enqueue(point);priceVolume = nextPriceVolume;volume = nextVolume;
        if (path is { } p)
        {
            var price = (double)trade.Price;var high = Math.Max(p.High, price);
            path = p with { Previous = price, High = high, Low = Math.Min(p.Low, price),
                Variation = p.Variation + Math.Abs(price - p.Previous), Pullback = Math.Max(p.Pullback, high - price) };
        }
        last = trade;return true;
    }

    public void Arm()
    {
        if (last is null || first is null) throw new InvalidOperationException("FEATURE.DC_OUTSIDE_RTH");
        if (!rthPrefixVerified) throw new InvalidOperationException("FEATURE.RTH_PREFIX_UNVERIFIED");
        var p = (double)last.Price;
        path = new(last.EventNs, p, p, p, p, 0, 0);
    }

    public void ExpireArm() => path = null;

    public double?[] AtCrossing(decimal threshold)
    {
        if (threshold <= 0 || path is null || last is null || first is null || volume <= 0)
            throw new InvalidOperationException("FEATURE.NOT_READY");
        if (!rthPrefixVerified) throw new InvalidOperationException("FEATURE.RTH_PREFIX_UNVERIFIED");
        var p = path;var price = (double)last.Price;var th = (double)threshold;
        var vwap = priceVolume / volume;var lagPoint = lag ?? first;
        var elapsedMinutes = (last.EventNs - lagPoint.EventNs) / 60_000_000_000d;
        var slope = elapsedMinutes > 0 ? (vwap - lagPoint.Value) / elapsedMinutes : 0;
        return [Math.Log(1 + (last.EventNs - p.DcNs) / 1_000_000_000d),
            p.Variation > 0 ? (price - p.DcPrice) / p.Variation : 0,
            p.Pullback / th, Math.Max(0, p.DcPrice - p.Low) / th, (price - vwap) / th, slope / th];
    }
}
