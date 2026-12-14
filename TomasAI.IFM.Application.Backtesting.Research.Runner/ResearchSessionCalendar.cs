using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Databento.Historical;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Explicit published session boundaries, never inferred from a price gap or a trade's outcome.</summary>
public sealed class ResearchSessionCalendar
{
    public sealed record Document
    {
        public int Version { get; init; }
        public string CalendarId { get; init; } = "";
        public string TimeZone { get; init; } = "";
        public DateOnly CoverageStart { get; init; }
        public DateOnly CoverageEnd { get; init; }
        public DateOnly[] NonTradingDates { get; init; } = [];
        public Dictionary<DateOnly, TimeOnly> EarlyCloses { get; init; } = [];
        public string[] SourceReferences { get; init; } = [];
    }
    readonly Document? document;
    readonly CmeFuturesMarketSessionCalendar? calendar;
    public string Id => document?.CalendarId ?? "LegacyNormalBreaksOnly.v1";
    public ResearchSessionCalendar(ResearchCalendarReference? reference)
    {
        if (reference is null) return;
        using var source = ResearchConfiguration.OpenVerified(reference.Path, reference.Sha256);
        document = JsonSerializer.Deserialize<Document>(source, ResearchConfiguration.Json) ?? throw new InvalidDataException("RESEARCH.EMPTY_MARKET_CALENDAR");
        if (document.Version != 1 || document.TimeZone != "America/New_York" || string.IsNullOrWhiteSpace(document.CalendarId)
            || document.CoverageStart == default || document.CoverageEnd <= document.CoverageStart || document.SourceReferences.Length == 0
            || document.NonTradingDates.Distinct().Count() != document.NonTradingDates.Length
            || document.EarlyCloses.Any(x => x.Value < new TimeOnly(8, 0) || x.Value > new TimeOnly(17, 0)
                || x.Value.Ticks % (5 * TimeSpan.TicksPerMinute) != 0 || x.Key < document.CoverageStart || x.Key > document.CoverageEnd)
            || document.NonTradingDates.Any(d => d < document.CoverageStart || d > document.CoverageEnd || document.EarlyCloses.ContainsKey(d)))
            throw new InvalidDataException("RESEARCH.MARKET_CALENDAR_INVALID");
        calendar = new(document.NonTradingDates, document.EarlyCloses);
    }
    public bool CanBridge(long beforeEndNs, long afterStartNs)
    {
        if (calendar is null) return NormalBreak(beforeEndNs, afterStartNs);
        var before = new DateTimeOffset(ResearchIndicators.Utc(beforeEndNs));
        var after = new DateTimeOffset(ResearchIndicators.Utc(afterStartNs));
        var date = calendar.GetValueDate(before);
        if (date < document!.CoverageStart || date > document.CoverageEnd || !calendar.IsTradingDate(date)) return false;
        var nextDate = calendar.NextBusinessDay(date);
        if (nextDate > document.CoverageEnd) return false;
        return calendar.GetIndicatorSession(date).EndUtc == before && calendar.GetIndicatorSession(nextDate).StartUtc == after;
    }
    static bool NormalBreak(long beforeEndNs, long afterStartNs)
    {
        var first = TimeZoneInfo.ConvertTimeFromUtc(ResearchIndicators.Utc(beforeEndNs), ResearchIndicators.Eastern);
        var next = TimeZoneInfo.ConvertTimeFromUtc(ResearchIndicators.Utc(afterStartNs), ResearchIndicators.Eastern);
        return first.TimeOfDay == TimeSpan.FromHours(17) && next.TimeOfDay == TimeSpan.FromHours(18)
            && (next.Date == first.Date && first.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday)
                || first.DayOfWeek == DayOfWeek.Friday && next.DayOfWeek == DayOfWeek.Sunday && next.Date == first.Date.AddDays(2));
    }
}
