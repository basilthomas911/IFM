using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record IndicatorSnapshot(decimal? Atr, decimal? Ema20, decimal? Ema50, decimal? Ema200,
    AdxValue? Adx, long FiveMinuteEndNs, long OneMinuteEndNs, long FiveMinuteObservedNs)
{
    public bool FullReady => Atr > 0 && Ema200.HasValue && Adx?.Change.HasValue == true;
}

public static class MarketContext
{
    public static int Classify(IndicatorSnapshot s)
    {
        if(s.Ema20 is null||s.Ema50 is null||s.Ema200 is null||s.Adx?.Adx is null)return 4;
        var a=s.Adx;
        if(s.Ema20>s.Ema50&&s.Ema50>s.Ema200&&a.Adx>=25&&a.PlusDi>a.MinusDi)return 0;
        if(s.Ema20<s.Ema50&&s.Ema50<s.Ema200&&a.Adx>=25&&a.PlusDi<a.MinusDi)return 1;
        return a.Adx<20?2:3;
    }
}

/// <summary>Caller supplies the qualified scheduled interval ends. Missing scheduled bars reset history;
/// scheduled breaks do not. Availability is explicitly simulated close+1 second, never recorded live timing.</summary>
public sealed class QualifiedIndicators(string contract, Func<long, long, bool>? scheduledAdjacent = null)
{
    FuturesEmaAccumulatorCheckpoint? ema;
    FuturesAtrAccumulatorCheckpoint? atr;
    OhlcAdx adx = new();
    long fiveEnd, minuteEnd, fiveObserved;
    decimal? atrValue;
    readonly Queue<(ResearchBar Bar, int Minutes)> pending = new();
    long lastAvailable = -1;

    public void Enqueue(ResearchBar bar, int minutes)
    {
        bar.Validate();
        if (minutes is not (1 or 5) || bar.EndNs - bar.StartNs != minutes * 60_000_000_000L
            || bar.AvailableNs != bar.EndNs + 1_000_000_000L || bar.AvailableNs < lastAvailable)
            throw new ArgumentException("Ordered completed 1m/5m bars with simulated close+1s availability required.");
        lastAvailable = bar.AvailableNs;
        pending.Enqueue((bar, minutes));
    }

    public IndicatorSnapshot At(long eventNs, long expectedFiveEndNs, long expectedMinuteEndNs)
    {
        while (pending.TryPeek(out var next) && next.Bar.AvailableNs <= eventNs)
        {
            pending.Dequeue();
            if (!next.Bar.Valid || !next.Bar.Complete)
            {
                if (next.Minutes == 5) { ema = null; atr = null; atrValue = null; fiveEnd = 0; }
                else { adx = new(); minuteEnd = 0; }
                continue;
            }
            if (next.Minutes == 1)
            {
                var scheduledBreak = minuteEnd != 0 && next.Bar.StartNs != minuteEnd
                    && scheduledAdjacent?.Invoke(minuteEnd, next.Bar.StartNs) == true;
                if (minuteEnd != 0 && next.Bar.StartNs != minuteEnd && !scheduledBreak) adx = new();
                adx.Apply(next.Bar, scheduledBreak); minuteEnd = next.Bar.EndNs;
            }
            else
            {
                if (fiveEnd != 0 && next.Bar.StartNs != fiveEnd
                    && scheduledAdjacent?.Invoke(fiveEnd, next.Bar.StartNs) != true)
                { ema = null; atr = null; atrValue = null; }
                var observation = ToSourceBar(next.Bar);
                var result = FuturesEmaAccumulator.Apply(ema, observation); ema = result.FuturesEmaCheckpoint;
                if (FuturesAtrWilderAccumulator.TryApply(observation, 14, atr, out var ar))
                { atr = ar.Checkpoint; atrValue = ar.AtrValue; }
                fiveEnd = next.Bar.EndNs;
                fiveObserved = next.Bar.LastMarketEventNs ?? next.Bar.EndNs - 100;
            }
        }
        var fiveReady = fiveEnd == expectedFiveEndNs;
        var oneReady = minuteEnd == expectedMinuteEndNs || minuteEnd == expectedMinuteEndNs - 60_000_000_000L;
        return new(fiveReady ? atrValue : null, fiveReady ? ema?.Ema20 : null,
            fiveReady ? ema?.Ema50 : null, fiveReady ? ema?.Ema200 : null,
            oneReady ? adx.Current : null, fiveEnd, minuteEnd, fiveObserved);
    }

    FuturesTradeSessionBarReadModel ToSourceBar(ResearchBar bar) => new()
    {
        ContractId = contract, TimeFrame = TimeFrameType.FiveMinutes,
        ObservationId = new(Identity($"{contract}|5|{bar.StartNs}")),
        IntervalStartUtc = Utc(bar.StartNs), IntervalEndUtc = Utc(bar.EndNs),
        CalculatedAtUtc = Utc(bar.AvailableNs), FirstMarketEventUtc = Utc(bar.StartNs),
        LastMarketEventUtc = Utc(bar.LastMarketEventNs ?? bar.EndNs - 100),
        Open = bar.Open, High = bar.High, Low = bar.Low, Close = bar.Close,
        IsComplete = true, IsValid = true, LastSourceSequence = bar.EndNs
    };
    public static DateTime Utc(long ns) => DateTime.UnixEpoch.AddTicks(ns / 100);
    public static Guid Identity(string text) => new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
}
