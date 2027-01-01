namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

/// <summary>Entry admission only. Source warmup and financial protection never depend on this gate.</summary>
public sealed class EsDailyEntryWorkflowWindow
{
    public static readonly TimeOnly DefaultOpen = new(9, 30);
    public static readonly TimeOnly DefaultClose = new(15, 45);
    readonly TimeOnly open, close;
    readonly TimeZoneInfo zone;
    readonly long maximumAgeNs;
    sealed record Bounds(long DayStart, long DayEnd, long Open, long Close);
    Bounds? cached;

    public EsDailyEntryWorkflowWindow(TimeOnly? open = null, TimeOnly? close = null,
        string timezone = "America/New_York", TimeSpan? maximumSignalAge = null)
    {
        this.open = open ?? DefaultOpen; this.close = close ?? DefaultClose;
        if (this.close <= this.open) throw new ArgumentException("Entry close must follow entry open.");
        zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var age = maximumSignalAge ?? TimeSpan.FromSeconds(1);
        if (age <= TimeSpan.Zero || age > TimeSpan.FromDays(1)) throw new ArgumentOutOfRangeException(nameof(maximumSignalAge));
        maximumAgeNs = checked(age.Ticks * 100);
    }

    public string? Rejection(long? generatedNs, long? processingNs)
    {
        if (generatedNs is not > 0 || processingNs is not > 0) return "GenerationTimeUnavailable";
        var generated = generatedNs.Value; var processing = processingNs.Value;
        var bounds = Volatile.Read(ref cached);
        if (bounds is null || generated < bounds.DayStart || generated >= bounds.DayEnd)
        {
            var utc = DateTimeOffset.UnixEpoch.AddTicks(generated / 100);
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);
            long At(DateOnly date, TimeOnly time) => checked((TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), zone).Ticks - DateTime.UnixEpoch.Ticks) * 100);
            bounds = new(At(day, TimeOnly.MinValue), At(day.AddDays(1), TimeOnly.MinValue), At(day, open), At(day, close));
            Volatile.Write(ref cached, bounds);
        }
        if (generated < bounds.Open || generated >= bounds.Close || processing < bounds.Open || processing >= bounds.Close)
            return "OutsideEntryWindow";
        return processing < generated || processing - generated > maximumAgeNs ? "EntrySignalNotCurrent" : null;
    }
}
