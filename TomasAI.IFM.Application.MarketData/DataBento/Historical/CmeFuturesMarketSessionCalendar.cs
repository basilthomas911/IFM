using TomasAI.IFM.Application.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.MarketData.Databento.Historical;

/// <summary>
/// Resolves CME-style futures value dates using America/New_York timezone rules, holidays, and early closes.
/// </summary>
public sealed class CmeFuturesMarketSessionCalendar :
    IMarketSessionCalendar,
    IFuturesExchangeBusinessCalendar
{
    readonly TimeZoneInfo _marketTimeZone;
    readonly HashSet<DateOnly> _holidays;
    readonly IReadOnlyDictionary<DateOnly, TimeOnly> _earlyCloses;

    /// <summary>Initializes the market session calendar.</summary>
    /// <param name="holidays">Configured non-trading value dates.</param>
    /// <param name="earlyCloses">Configured local early-close times by value date.</param>
    public CmeFuturesMarketSessionCalendar(
        IEnumerable<DateOnly>? holidays = null,
        IReadOnlyDictionary<DateOnly, TimeOnly>? earlyCloses = null)
    {
        _marketTimeZone = ResolveNewYorkTimeZone();
        _holidays = holidays?.ToHashSet() ?? [];
        _earlyCloses = earlyCloses ?? new Dictionary<DateOnly, TimeOnly>();
    }

    // CME Globex equity-index Thanksgiving schedule, in America/New_York.
    // https://www.cmegroup.com/trading-hours.html
    // Explicit injected schedules remain authoritative for other products/calendars.
    static readonly IReadOnlyDictionary<DateOnly, TimeOnly> PublishedEarlyCloses =
        new Dictionary<DateOnly, TimeOnly>
        {
            [new(2026, 11, 26)] = new(13, 0),
            [new(2026, 11, 27)] = new(13, 15)
        };

    /// <summary>Uses published equity-index trading halts for indicator coverage,
    /// independently of the position ledger's regular-session sealing boundary.</summary>
    public MarketSessionBounds GetIndicatorSession(DateOnly valueDate)
    {
        var session = GetSession(valueDate);
        if (_earlyCloses.ContainsKey(valueDate) || !PublishedEarlyCloses.TryGetValue(valueDate, out var close))
            return session;
        return new(valueDate, session.StartUtc, new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(
            valueDate.ToDateTime(close, DateTimeKind.Unspecified), _marketTimeZone)));
    }

    /// <inheritdoc/>
    public DateOnly GetValueDate(DateTimeOffset exchangeTimestampUtc)
    {
        if (exchangeTimestampUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Exchange timestamp must be UTC.", nameof(exchangeTimestampUtc));
        var local = TimeZoneInfo.ConvertTime(exchangeTimestampUtc, _marketTimeZone);
        var date = DateOnly.FromDateTime(local.DateTime);
        return TimeOnly.FromDateTime(local.DateTime) >= new TimeOnly(18, 0)
            ? date.AddDays(1)
            : date;
    }

    /// <inheritdoc/>
    public MarketSessionBounds GetSession(DateOnly valueDate)
    {
        if (!IsTradingDate(valueDate))
            throw new ArgumentException($"{valueDate:yyyy-MM-dd} is not a configured trading date.", nameof(valueDate));
        var startLocal = valueDate.AddDays(-1).ToDateTime(new TimeOnly(18, 0), DateTimeKind.Unspecified);
        var close = _earlyCloses.TryGetValue(valueDate, out var earlyClose)
            ? earlyClose
            : new TimeOnly(17, 0);
        var endLocal = valueDate.ToDateTime(close, DateTimeKind.Unspecified);
        return new(
            valueDate,
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(startLocal, _marketTimeZone)),
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(endLocal, _marketTimeZone)));
    }

    /// <inheritdoc/>
    public bool IsTradingDate(DateOnly valueDate) =>
        valueDate.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
        && !_holidays.Contains(valueDate);

    public bool IsBusinessDay(DateOnly valueDate) => IsTradingDate(valueDate);

    public DateOnly PreviousBusinessDay(DateOnly valueDate)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(valueDate, default);
        var candidate = valueDate.AddDays(-1);
        while (!IsBusinessDay(candidate))
            candidate = candidate.AddDays(-1);
        return candidate;
    }

    public DateOnly NextBusinessDay(DateOnly valueDate)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(valueDate, default);
        var candidate = valueDate.AddDays(1);
        while (!IsBusinessDay(candidate))
            candidate = candidate.AddDays(1);
        return candidate;
    }

    public DateOnly GetPreparationDate(DateOnly effectiveValueDate) =>
        PreviousBusinessDay(effectiveValueDate);

    static TimeZoneInfo ResolveNewYorkTimeZone()
    {
        foreach (var id in new[] { "America/New_York", "Eastern Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { /* Cancellation or optional observation must not abort the enclosing shutdown/recovery boundary. */ }
        }
        throw new TimeZoneNotFoundException("The New York market timezone is unavailable.");
    }
}
