using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;

public sealed class ResearchRecordedSeedTheoryAttribute : TheoryAttribute
{
    public ResearchRecordedSeedTheoryAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_RESEARCH_REAL_INPUT_CONFIGURATION")))
            Skip = "Opt-in recorded local input: set IFM_RESEARCH_REAL_INPUT_CONFIGURATION; no acquisition or application services.";
    }
}
public sealed class ResearchRecordedSeedTests
{
    [ResearchRecordedSeedTheory]
    [InlineData("2024-12-02")]
    [InlineData("2025-12-01")]
    [InlineData("2026-01-02")]
    [InlineData("2026-04-06")]
    [InlineData("2026-07-06")]
    [InlineData("2026-11-30")]
    public void Recorded_holiday_boundary_seed_and_overnight_ticks_have_a_genuine_cohort_at_RTH_open(string valueDate)
    {
        var path = Environment.GetEnvironmentVariable("IFM_RESEARCH_REAL_INPUT_CONFIGURATION")!;
        var config = JsonSerializer.Deserialize<ResearchConfiguration>(File.ReadAllBytes(path), ResearchConfiguration.Json)!;
        config.Validate();
        var day = DateOnly.ParseExact(valueDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var input = Assert.Single(config.Files, f => f.Sessions.Any(s => s.Date == day));
        var calendar = new ResearchSessionCalendar(config.MarketCalendar);
        var indicators = new ResearchIndicators(input.Contract, calendar);
        var legacy = new ResearchIndicators(input.Contract);
        var seed = input.Warmup![valueDate];
        indicators.Warmup(seed); legacy.Warmup(seed);
        var openNs = ResearchIndicators.Ns(ResearchIndicators.At(day, 9, 30));
        using var reader = new BinaryReader(ResearchConfiguration.OpenVerified(input.Path, input.Sha256));
        ResearchIndicators.Bar? current = null;
        var checkedTicks = 0;
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var ns = reader.ReadInt64(); var price = reader.ReadInt32() / 4m; var size = reader.ReadUInt32();
            Assert.True(size > 0);
            var bucket = ns / (300 * ResearchIndicators.Second) * (300 * ResearchIndicators.Second);
            if (current is not null && current.Start != bucket) { indicators.Enqueue(current); legacy.Enqueue(current); current = null; }
            current = current is null ? new(bucket, price, price, price, price, ns)
                : current with { High = Math.Max(current.High, price), Low = Math.Min(current.Low, price), Close = price, LastNs = ns };
            var expected = (ns - ResearchIndicators.Second) / (300 * ResearchIndicators.Second) * (300 * ResearchIndicators.Second);
            var actual = indicators.At(ns, expected); var old = legacy.At(ns, expected);
            if (ns >= openNs)
            {
                if (valueDate == "2025-12-01") Assert.Null(old);
                Assert.NotNull(actual); Assert.True(actual.Ema200 > 0 && actual.Atr14 > 0);
                Assert.True(actual.PublishedNs <= ns); Assert.Equal(expected, actual.BarEndNs);
                if (++checkedTicks == 100) break;
            }
        }
        Assert.Equal(100, checkedTicks);
    }
}
