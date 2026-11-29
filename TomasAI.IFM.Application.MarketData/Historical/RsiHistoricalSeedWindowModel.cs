using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
namespace TomasAI.IFM.Application.MarketData.Historical;
/// <summary>Completed session-aligned RSI intervals, including previous trading sessions and Daily closes.</summary>
public static class RsiHistoricalSeedWindowModel
{
    /// <summary>Gets traded coverage for indicators without changing financial ledger session boundaries.</summary>
    public static MarketSessionBounds GetSession(IMarketSessionCalendar calendar, DateOnly date)
        => calendar is CmeFuturesMarketSessionCalendar cme ? cme.GetIndicatorSession(date) : calendar.GetSession(date);

    public static MarketSessionBounds[] Create(TimeFrameType interval, int count, DateTimeOffset asOfUtc, IMarketSessionCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (count is < 1 or > 512 || asOfUtc == default || asOfUtc.Offset != TimeSpan.Zero) throw new ArgumentException("RSI.SEED_REQUEST_INVALID",nameof(interval));
        var duration = interval switch
        {
            TimeFrameType.FifteenSeconds => TimeSpan.FromSeconds(15),
            TimeFrameType.OneMinute => TimeSpan.FromMinutes(1),
            TimeFrameType.FiveMinutes => TimeSpan.FromMinutes(5),
            TimeFrameType.FifteenMinutes => TimeSpan.FromMinutes(15),
            TimeFrameType.OneHour => TimeSpan.FromHours(1),
            TimeFrameType.FourHours => TimeSpan.FromHours(4),
            TimeFrameType.Daily => TimeSpan.FromDays(1),
            _ => throw new ArgumentException("RSI.SEED_INTERVAL_UNSUPPORTED",nameof(interval))        };
        var result = new List<MarketSessionBounds>(); var date = DateOnly.FromDateTime(asOfUtc.UtcDateTime).AddDays(1);
        for (var lookback = 0; lookback < 1024 && result.Count < count; lookback++, date = date.AddDays(-1))
        {
            if (!calendar.IsTradingDate(date)) continue;
            var session = GetSession(calendar, date);
            if (interval == TimeFrameType.Daily)
            {
                if (session.EndUtc <= asOfUtc) result.Add(session);
                continue;
            }
            var intervals = (int)Math.Ceiling((session.EndUtc - session.StartUtc) / duration);
            for (var index = intervals - 1; index >= 0 && result.Count < count; index--)
            {
                var start = session.StartUtc + index * duration; var end = start + duration; if (end > session.EndUtc) end = session.EndUtc;
                if (end <= asOfUtc) result.Add(new(date, start, end));
            }
        }
        if (result.Count != count) return [];
        result.Reverse(); return result.ToArray();
    }
    /// <summary>Finds a real trading interval without counting closed-market gaps as bars.</summary>
    /// <param name="windows">Chronologically ordered completed trading intervals.</param>
    /// <param name="timestamp">The source trade timestamp.</param>
    /// <returns>The containing interval index, or minus one outside an interval.</returns>
    public static int FindIntervalIndex(IReadOnlyList<MarketSessionBounds> windows, DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var low = 0;
        var high = windows.Count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            if (timestamp < windows[middle].StartUtc) high = middle - 1;
            else if (timestamp >= windows[middle].EndUtc) low = middle + 1;
            else return middle;
        }
        return -1;
    }
}
