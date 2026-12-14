using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Futures.Position.Plan.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;

namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record EpisodeResolution(int? Label, string Reason, long AtNs);
public sealed record StopAudit(decimal Extreme, decimal Stop, decimal TickTrigger, bool Tightened, bool Reached);

/// <summary>A virtual research wave. No order, financial position or trading-data persistence is created.</summary>
public sealed class ResearchEpisode
{
    readonly StrategyPositionSnapshot position;
    StrategyTradePlanSnapshot? previous;
    long lastNs;
    public Guid Id { get; }
    public string DcSourceId { get; }
    public int Direction { get; }
    public decimal DcPrice { get; }
    public decimal Threshold { get; }
    public long DcNs { get; }
    public long CutoffNs { get; }
    public StopAudit? Stop { get; private set; }
    public EpisodeResolution? Resolution { get; private set; }
    public ResearchEpisode(string contract, string sourceDcIdentity, int direction, decimal price, decimal threshold,
        long dcNs, long cutoffNs, DailyItiAtrThreshold atr)
    {
        if (direction is not (-1 or 1) || price <= 0 || threshold <= 0 || cutoffNs <= dcNs
            || !atr.IsUsableAt(contract, QualifiedIndicators.Utc(dcNs))
            || TomasAI.IFM.Shared.AlgoMath.DecimalCompatibility.FromDouble(atr.Value) != threshold)
            throw new ArgumentException("Genuine DC with usable matching ATR and positive virtual geometry required.");
        Id = QualifiedIndicators.Identity(sourceDcIdentity); Direction = direction; DcPrice = price;
        DcSourceId=sourceDcIdentity;
        lastNs=dcNs;
        Threshold = threshold; DcNs = dcNs; CutoffNs = cutoffNs;
        position = new()
        {
            Id = new(default, Id), IsOpen = true,
            Legs = [new() { TradeLegId = Id, ContractId = contract, SignedQuantity = direction, OpeningPrice = price }],
            DailyFuturesEntry = new() { ContractId = contract, DcTriggerId = Id, DcPrice = price,
                Threshold = threshold, DcAtUtc = QualifiedIndicators.Utc(dcNs), Atr = atr }
        };
    }

    public StopAudit Advance(long ns, decimal price, IntrinsicTimeModeType? finalMode = null,
        int? eventDirection = null, double? bandLevel = null, int maximumDataAgeSeconds = 30)
    {
        if (Resolution is not null) throw new InvalidOperationException("Resolved episodes cannot be advanced.");
        if (ns < lastNs || price <= 0 || maximumDataAgeSeconds<1) throw new ArgumentException("Invalid/unordered virtual tick.");
        lastNs=ns;
        if (ns >= CutoffNs) { Resolution = new(0, "SessionCutoff", CutoffNs); return Stop!; }
        var time = QualifiedIndicators.Utc(ns);
        var current = position with { AsOfUtc = time, Legs = [position.Legs[0] with { CurrentPrice = price, LastPriceAtUtc = time }] };
        var stop = FuturesTrailingStopModel.Calculate(current, new() { MaximumDataAgeSeconds = maximumDataAgeSeconds }, previous, time);
        previous = new() { Position = current, FuturesTrailingExtremePrice = stop.ExtremePrice,
            FuturesStopPrice = stop.StopPrice, FuturesTrailTightened = stop.Tightened };
        var trigger = Direction > 0 ? decimal.Floor(stop.StopPrice / .25m) * .25m : decimal.Ceiling(stop.StopPrice / .25m) * .25m;
        Stop = new(stop.ExtremePrice, stop.StopPrice, trigger, stop.Tightened, stop.Reached);
        // Resolve before any active forecast. A favorable structural extension cannot simultaneously hit its carried stop.
        if (stop.Reached) Resolution = new(0, "StopFirst", ns);
        else if (finalMode == IntrinsicTimeModeType.TrendDirectionChanged && eventDirection != Direction)
            Resolution = new(0, "OppositeDc", ns);
        else if (finalMode == IntrinsicTimeModeType.TrendOvershootExtended && eventDirection == Direction && bandLevel > 1)
            Resolution = new(1, "FirstExtension", ns);
        return Stop;
    }
    public void Censor(long ns, string reason)
    {
        if (Resolution is null) Resolution = new(null, reason, ns);
    }
}

public static class ResearchDetector
{
    public static bool Advance(string contract, DateOnly date, long ns, decimal price, DailyItiAtrThreshold? atr,
        FuturesItiSignalV2ReadModel? previous, out FuturesItiSignalV2ReadModel signal)
        => FuturesItiSignalCompute.TryCompute(new GenerateFuturesItiSignalCommand(contract, date, TimeFrameType.Daily,
            QualifiedIndicators.Utc(ns), (double)price, 0) { RequireDailyAtr = true, DailyAtr = atr }, previous, out signal);

    public static int? Canonical(IntrinsicTimeModeType mode) => (int)mode switch
    { 2 => 0, 1 => 1, 3 => 2, 7 => 3, 8 => 4, 0 => 5,
        4 or 5 or 6 => null, _ => throw new ArgumentException("Unknown detector mode.") };

    public static decimal? Project(FuturesItiSignalV2ReadModel postCurrent, long ns, decimal price)
    {
        var sign = postCurrent.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1;
        var p0 = (decimal)postCurrent.TrendPrice; var delta = (decimal)postCurrent.Threshold;
        if (delta <= 0 || postCurrent.DailyAtr is null) return null;
        var extreme = (decimal)postCurrent.TrendExtreme;
        var boundary = sign > 0 ? Math.Max(price, Math.Max(p0 + delta, extreme + .20m * delta))
            : Math.Min(price, Math.Min(p0 - delta, extreme - .20m * delta));
        // Start at the nearest favorable grid point. Preserve binary64 detector comparisons at equality.
        var candidate = sign > 0 ? decimal.Ceiling(boundary / .25m) * .25m : decimal.Floor(boundary / .25m) * .25m;
        for (var count = 0; count < 10000; count++, candidate += sign * .25m)
        {
            if (candidate <= 0) return null;
            if (Advance(postCurrent.ContractId, postCurrent.ValueDate, ns, candidate, postCurrent.DailyAtr,
                postCurrent with { }, out var result) && result.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended)
                return candidate;
        }
        return null;
    }
}
