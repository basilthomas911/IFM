using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;

public sealed class ResearchSessionCalendarTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "ifm-research-calendar-" + Guid.NewGuid().ToString("N"));
    ResearchSessionCalendar Calendar()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "calendar.json");
        var document = new ResearchSessionCalendar.Document
        {
            Version = 1, CalendarId = "IndependentCalendarFixture.v1", TimeZone = "America/New_York",
            CoverageStart = new(2024, 1, 1), CoverageEnd = new(2026, 12, 31),
            NonTradingDates = [new(2025, 12, 25)],
            EarlyCloses = new() { [new(2025, 11, 28)] = new(13, 15), [new(2025, 12, 24)] = new(13, 15) },
            SourceReferences = ["ControlledCalendarFixture;NotExchangeCoverage"]
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, ResearchConfiguration.Json); File.WriteAllBytes(path, bytes);
        return new(new(path, Convert.ToHexStringLower(SHA256.HashData(bytes))));
    }
    static long At(int year, int month, int day, int hour, int minute = 0) => ResearchIndicators.Ns(ResearchIndicators.At(new(year, month, day), hour, minute));
    [Fact] public void Exact_published_holiday_weekend_bridges_without_invented_bars()
    {
        var calendar = Calendar();
        Assert.True(calendar.CanBridge(At(2025, 11, 28, 13, 15), At(2025, 11, 30, 18)));
        Assert.False(calendar.CanBridge(At(2025, 11, 28, 2, 45), At(2025, 11, 28, 8, 30)));
        Assert.False(calendar.CanBridge(At(2025, 11, 28, 13, 10), At(2025, 11, 30, 18)));
    }
    [Fact] public void Full_holiday_is_skipped_only_when_explicitly_declared()
    {
        var calendar = Calendar();
        Assert.True(calendar.CanBridge(At(2025, 12, 24, 13, 15), At(2025, 12, 25, 18)));
        Assert.False(calendar.CanBridge(At(2025, 12, 24, 13, 15), At(2025, 12, 24, 18)));
    }
    [Fact] public void Real_bar_count_after_outage_plus_holiday_weekend_is_sufficient_at_monday_open()
    {
        var calendar = Calendar();
        var current = new ResearchIndicators("ES20251219", calendar);
        var legacy = new ResearchIndicators("ES20251219");
        void Bar(long ns)
        {
            var b = new ResearchIndicators.Bar(ns, 6000, 6001, 5999, 6000, ns + 299 * ResearchIndicators.Second);
            current.Enqueue(b); legacy.Enqueue(b);
        }
        var friday = At(2025, 11, 28, 8, 30);
        for (var i = 0; i < 57; i++) Bar(friday + i * 300 * ResearchIndicators.Second);
        var sunday = At(2025, 11, 30, 18);
        for (var i = 0; i < 186; i++) Bar(sunday + i * 300 * ResearchIndicators.Second);
        var now = At(2025, 12, 1, 9, 30); var expected = At(2025, 12, 1, 9, 25);
        Assert.Null(legacy.At(now, expected));
        var actual = current.At(now, expected);
        Assert.NotNull(actual); Assert.Equal(6000, actual.Ema200); Assert.Equal(2, actual.Atr14);
        Assert.True(actual.PublishedNs <= now);
    }
    public void Dispose()
    {
        if (Directory.Exists(root) && Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            Directory.Delete(root, recursive: true);
    }
}
