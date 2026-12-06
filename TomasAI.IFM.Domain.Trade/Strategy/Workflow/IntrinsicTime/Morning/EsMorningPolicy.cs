namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

/// <summary>Versioned research candidates; neither identity changes existing daily-position policies.</summary>
public enum EsMorningCandidate { Bullish, Bearish }

/// <summary>Price geometry and time rules shared by admission, replay and position monitoring.</summary>
public static class EsMorningPolicy
{
    public const string Bullish = Shared.EsMorningEntryEvidence.BullishPolicy;
    public const string Bearish = Shared.EsMorningEntryEvidence.BearishPolicy;
    public const decimal Tick = .25m;
    public const decimal Multiplier = 50m;
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static string Identity(EsMorningCandidate candidate) => candidate switch
    {
        EsMorningCandidate.Bullish => Bullish,
        EsMorningCandidate.Bearish => Bearish,
        _ => throw new ArgumentOutOfRangeException(nameof(candidate))
    };

    public static int Direction(EsMorningCandidate candidate) => candidate switch
    {
        EsMorningCandidate.Bullish => 1,
        EsMorningCandidate.Bearish => -1,
        _ => throw new ArgumentOutOfRangeException(nameof(candidate))
    };

    public static decimal Threshold(EsMorningCandidate candidate, decimal rawAtr)
    {
        _ = Identity(candidate);
        if (candidate == EsMorningCandidate.Bearish) return 15m;
        if (rawAtr <= 0) throw new ArgumentOutOfRangeException(nameof(rawAtr));
        return Math.Max(rawAtr, 10m);
    }

    public static bool Crossed(EsMorningCandidate candidate, decimal dcPrice, decimal threshold, decimal price)
    {
        if (dcPrice <= 0 || threshold <= 0 || price <= 0) throw new ArgumentOutOfRangeException(nameof(price));
        return Direction(candidate) * (price - dcPrice) >= threshold * (candidate == EsMorningCandidate.Bullish ? .25m : .50m);
    }

    public static decimal TrailDistance(EsMorningCandidate candidate, decimal threshold, decimal fill, decimal target)
    {
        if (threshold <= 0 || fill <= 0 || target <= 0 || Direction(candidate) * (target - fill) <= 0)
            throw new ArgumentException("ENTRY.PROTECTION.TARGET_PASSED");
        var distance = candidate == EsMorningCandidate.Bullish ? threshold : fill - target;
        return decimal.Ceiling(distance / Tick) * Tick;
    }

    /// <summary>Allocation cap only. Risk and current margin authority may still reduce quantity to zero.</summary>
    public static int AllocationCap(decimal closedEquity, int deploymentCap = 1)
    {
        if (deploymentCap < 0 || deploymentCap > 100) throw new ArgumentOutOfRangeException(nameof(deploymentCap));
        if (closedEquity <= 0) return 0;
        return (int)Math.Min(deploymentCap, Math.Max(1m, decimal.Floor(closedEquity / 50_000m)));
    }

    public static bool EntryAllowed(DateTime atUtc)
    {
        RequireUtc(atUtc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(atUtc, Eastern);
        return local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
            && local.TimeOfDay >= TimeSpan.FromHours(9.5) && local.TimeOfDay < TimeSpan.FromHours(11);
    }

    /// <summary>Most recent scheduled completed five-minute end, with one-second research availability.</summary>
    public static DateTime AvailableBarEnd(DateTime atUtc)
    {
        RequireUtc(atUtc);
        var ticks = atUtc.AddSeconds(-1).Ticks;
        return new(ticks - ticks % TimeSpan.FromMinutes(5).Ticks, DateTimeKind.Utc);
    }

    public static void RequireUtc(DateTime atUtc)
    {
        if (atUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("An explicit UTC event time is required.", nameof(atUtc));
    }
}
