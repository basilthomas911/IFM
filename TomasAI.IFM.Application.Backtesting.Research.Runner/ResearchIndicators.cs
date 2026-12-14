using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Simulation availability adapter over the owning C# EMA and Wilder ATR accumulators.</summary>
public sealed class ResearchIndicators(string contract, ResearchSessionCalendar? sessionCalendar = null)
{
    public const long Second = 1_000_000_000;
    FuturesEmaAccumulatorCheckpoint? ema;
    FuturesAtrAccumulatorCheckpoint? atr;
    decimal? atrValue;
    long end, queuedThrough;
    readonly Queue<Bar> pending = new();
    public sealed record Bar(long Start, decimal Open, decimal High, decimal Low, decimal Close, long LastNs);
    public void Enqueue(Bar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        var width = 300 * Second;
        if (bar.Start <= 0 || bar.Start % width != 0 || bar.Start > long.MaxValue - width - Second
            || bar.Start < Math.Max(end, queuedThrough)
            || bar.Open <= 0 || bar.High <= 0 || bar.Low <= 0 || bar.Close <= 0
            || bar.High < bar.Low || bar.Open < bar.Low || bar.Open > bar.High || bar.Close < bar.Low || bar.Close > bar.High
            || bar.LastNs < bar.Start || bar.LastNs >= bar.Start + width)
            throw new InvalidDataException("RESEARCH.WARMUP_BAR_INVALID");
        pending.Enqueue(bar);
        queuedThrough = bar.Start + width;
    }
    public void Warmup(ResearchWarmup source)
    {
        using var reader = new StreamReader(ResearchConfiguration.OpenVerified(source.Path, source.Sha256));
        reader.ReadLine();
        while (reader.ReadLine() is { } line)
        {
            var f = line.Split(',');
            if (f.Length < 8) throw new InvalidDataException("RESEARCH.WARMUP_BAR_INVALID");
            long Ns(int i) => checked((DateTimeOffset.Parse(f[i], CultureInfo.InvariantCulture).UtcTicks - DateTime.UnixEpoch.Ticks) * 100);
            decimal V(int i) => decimal.Parse(f[i], CultureInfo.InvariantCulture);
            var start = Ns(0);
            if (Ns(1) != checked(start + 300 * Second)) throw new InvalidDataException("RESEARCH.WARMUP_BAR_INVALID");
            Enqueue(new(start, V(2), V(3), V(4), V(5), Ns(7)));
        }
    }
    public EsDailyIndicatorEvidence? At(long ns, long expectedEnd)
    {
        while (pending.TryPeek(out var b) && b.Start + 301 * Second <= ns)
        {
            pending.Dequeue();
            if (end != 0 && b.Start != end && !(sessionCalendar?.CanBridge(end, b.Start) ?? ScheduledBreak(end, b.Start)))
            { ema = null; atr = null; atrValue = null; }
            var nextEnd = b.Start + 300 * Second;
            var source = new FuturesTradeSessionBarReadModel
            {
                ContractId = contract, TimeFrame = TimeFrameType.FiveMinutes,
                ObservationId = new(Id($"{contract}|5|{b.Start}")),
                IntervalStartUtc = Utc(b.Start), IntervalEndUtc = Utc(nextEnd), CalculatedAtUtc = Utc(nextEnd + Second),
                FirstMarketEventUtc = Utc(b.Start), LastMarketEventUtc = Utc(b.LastNs),
                Open = b.Open, High = b.High, Low = b.Low, Close = b.Close,
                IsComplete = true, IsValid = true, LastSourceSequence = nextEnd
            };
            ema = FuturesEmaAccumulator.Apply(ema, source).FuturesEmaCheckpoint;
            if (FuturesAtrWilderAccumulator.TryApply(source, 14, atr, out var result)) { atr = result.Checkpoint; atrValue = result.AtrValue; }
            end = nextEnd;
        }
        if (end != expectedEnd || ns < end + Second || atrValue is not > 0 || ema?.Ema20 is null || ema.Ema50 is null || ema.Ema200 is null) return null;
        return new() { BarEndNs = end, PublishedNs = end + Second, EmaEventId = Id($"EMA|{contract}|{end}"),
            AtrEventId = Id($"ATR|{contract}|{end}"), Ema20 = (double)ema.Ema20.Value,
            Ema50 = (double)ema.Ema50.Value, Ema200 = (double)ema.Ema200.Value, Atr14 = (double)atrValue.Value };
    }
    static bool ScheduledBreak(long a, long b)
    {
        // Only the known daily maintenance/weekend session boundary bridges a bar gap.
        var first = TimeZoneInfo.ConvertTimeFromUtc(Utc(a), Eastern);
        var next = TimeZoneInfo.ConvertTimeFromUtc(Utc(b), Eastern);
        return first.TimeOfDay == TimeSpan.FromHours(17) && next.TimeOfDay == TimeSpan.FromHours(18)
            && (next.Date == first.Date && first.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday)
                || first.DayOfWeek == DayOfWeek.Friday && next.DayOfWeek == DayOfWeek.Sunday && next.Date == first.Date.AddDays(2));
    }
    public static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public static DateTime Utc(long ns) => DateTime.UnixEpoch.AddTicks(ns / 100);
    public static long Ns(DateTime utc) => (utc.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    public static DateTime At(DateOnly date, int hour, int minute = 0) => TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(hour, minute)), Eastern);
    public static Guid Id(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
}
