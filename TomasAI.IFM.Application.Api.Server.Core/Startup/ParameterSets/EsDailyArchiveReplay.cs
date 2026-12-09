using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyArchiveTrade(long EventNs, decimal Price, long Size);
public sealed record EsDailyArchiveBar(long StartNs, long EndNs, decimal Open, decimal High, decimal Low, decimal Close, long LastTradeNs);

/// <summary>Historical capture only: real source prices/sizes, current production indicator accumulators and detector.
/// Publication is the explicit archived close+one-second convention, never represented as live delivery evidence.</summary>
public static class EsDailyArchiveReplay
{
    public const string Version = "ES.Daily.LocalArchiveCapture.v1";
    const long Second = 1_000_000_000;
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public static EsDailyHistorySession Calculate(EsDailySessionEntityId id, DateTime rthOpen, DateTime flatten,
        IEnumerable<EsDailyArchiveBar> warmup, IEnumerable<EsDailyArchiveTrade> trades, bool eligible, string eligibilityReason,
        CancellationToken token = default)
    {
        var indicators = new Indicators(id.Contract);
        foreach (var bar in warmup) indicators.Apply(bar);
        EsDailyArchiveBar? forming = null;
        var pending = new Queue<EsDailyArchiveBar>();
        var detector = new EsDailyOriginalAsymmetricDetector();
        var state = new EsDailySessionDefinition { Id = id, Activation = new()
        { CaptureOnly = true, SourceEpoch = Identity(id.Format()), History = new(id.HistoryId, 0, [], []),
            RthOpenUtc = rthOpen, FlattenUtc = flatten, CalendarVersion = "ES.Daily.ExchangeCalendar.v1", SourceResolution = "RawTrades.v1" } };
        long rows = 0, last = 0; bool rthUnqualified = false;
        foreach (var trade in trades)
        {
            if ((++rows & 4095) == 0) token.ThrowIfCancellationRequested();
            if (trade.EventNs < last || trade.Price <= 0 || trade.Price % .25m != 0 || trade.Size <= 0)
                throw new InvalidDataException("ES_DAILY.ARCHIVE_TRADE_INVALID_OR_UNORDERED");
            last = trade.EventNs;
            var bucket = trade.EventNs / (300 * Second) * (300 * Second);
            if (forming is not null && forming.StartNs != bucket) { pending.Enqueue(forming); forming = null; }
            forming = forming is null ? new(bucket, bucket + 300 * Second, trade.Price, trade.Price, trade.Price, trade.Price, trade.EventNs)
                : forming with { High = Math.Max(forming.High, trade.Price), Low = Math.Min(forming.Low, trade.Price), Close = trade.Price, LastTradeNs = trade.EventNs };
            while (pending.TryPeek(out var bar) && bar.EndNs + Second <= trade.EventNs) indicators.Apply(pending.Dequeue());
            var evidence = indicators.At(trade.EventNs);
            if (evidence is null)
            {
                if (Utc(trade.EventNs) >= rthOpen && Utc(trade.EventNs) < flatten) rthUnqualified = true;
                // Pre-initialization frames cannot create a DC or invent an ATR.
                state = state with { LastOrdinal = rows, LastEventNs = trade.EventNs, LastPrice = trade.Price };
                continue;
            }
            if (state.Completed) continue;
            state = EsDailySessionCalculation.Observe(state, new(rows, trade.EventNs, trade.Price, trade.Size, evidence), detector);
        }
        if (rows == 0) throw new InvalidDataException("ES_DAILY.ARCHIVE_EMPTY_SESSION");
        var qualified = eligible && state.Completed && !rthUnqualified;
        return new() { Date = id.Date, Contract = id.Contract, SourceLineage = id.SourceLineage, SourceResolution = "RawTrades.v1",
            Eligible = qualified, EligibilityReason = qualified ? eligibilityReason : !eligible ? eligibilityReason
                : !state.Completed ? "ArchiveMissingCutoffCoverage" : "ArchiveUnqualifiedRthIndicators",
            SourceOrdinal = rows, CompletedThroughNs = last, Waves = state.HistoricalWaves, MorningRows = state.MorningRows };
    }

    public static long Ns(DateTime utc) => checked((utc.Ticks - DateTime.UnixEpoch.Ticks) * 100);
    static DateTime Utc(long ns) => DateTime.UnixEpoch.AddTicks(ns / 100);
    static Guid Identity(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));

    sealed class Indicators(string contract)
    {
        FuturesEmaAccumulatorCheckpoint? ema;
        FuturesAtrAccumulatorCheckpoint? atr;
        decimal? atrValue;
        long end;
        EsDailyIndicatorEvidence? readyEvidence;
        public void Apply(EsDailyArchiveBar bar)
        {
            // Evidence contains only immutable scalar fields. It belongs to this
            // instance's applied bar and cannot survive an apply/reset/gap.
            readyEvidence = null;
            if (bar.EndNs - bar.StartNs != 300 * Second || bar.High < bar.Low || bar.Close > bar.High || bar.Close < bar.Low
                || bar.LastTradeNs < bar.StartNs || bar.LastTradeNs >= bar.EndNs || bar.StartNs < end)
                throw new InvalidDataException("ES_DAILY.ARCHIVE_BAR_INVALID");
            if (end != 0 && bar.StartNs != end && !ScheduledBreak(end, bar.StartNs)) { ema = null; atr = null; atrValue = null; }
            var observation = new FuturesTradeSessionBarReadModel { ContractId = contract, TimeFrame = TimeFrameType.FiveMinutes,
                ObservationId = new(Identity($"{contract}|5|{bar.StartNs}")), IntervalStartUtc = Utc(bar.StartNs), IntervalEndUtc = Utc(bar.EndNs),
                CalculatedAtUtc = Utc(bar.EndNs + Second), FirstMarketEventUtc = Utc(bar.StartNs), LastMarketEventUtc = Utc(bar.LastTradeNs),
                Open = bar.Open, High = bar.High, Low = bar.Low, Close = bar.Close, IsComplete = true, IsValid = true, LastSourceSequence = bar.EndNs };
            ema = FuturesEmaAccumulator.Apply(ema, observation).FuturesEmaCheckpoint;
            if (FuturesAtrWilderAccumulator.TryApply(observation, 14, atr, out var result)) { atr = result.Checkpoint; atrValue = result.AtrValue; }
            end = bar.EndNs;
        }
        public EsDailyIndicatorEvidence? At(long ns)
        {
            var expected = (ns - Second) / (300 * Second) * (300 * Second);
            return end == expected && atrValue > 0 && ema?.Ema20 is { } e20 && ema.Ema50 is { } e50 && ema.Ema200 is { } e200
                ? readyEvidence ??= new() { BarEndNs = end, PublishedNs = end + Second, Ema20 = (double)e20, Ema50 = (double)e50, Ema200 = (double)e200,
                    Atr14 = (double)atrValue.Value, EmaEventId = Identity($"archive-ema|{contract}|{end}"), AtrEventId = Identity($"archive-atr|{contract}|{end}") }
                : null;
        }
        static bool ScheduledBreak(long beforeNs, long afterNs)
        {
            var before = TimeZoneInfo.ConvertTimeFromUtc(Utc(beforeNs), Eastern); var after = TimeZoneInfo.ConvertTimeFromUtc(Utc(afterNs), Eastern);
            if (before.TimeOfDay != TimeSpan.FromHours(17) || after.TimeOfDay != TimeSpan.FromHours(18)) return false;
            return before.Date == after.Date && before.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday)
                || before.DayOfWeek == DayOfWeek.Friday && after.DayOfWeek == DayOfWeek.Sunday && after.Date == before.Date.AddDays(2);
        }
    }
}
