using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;

public sealed class ResearchInputSafetyTests : IDisposable
{
    const long Width = 300 * ResearchIndicators.Second;
    readonly string root = Path.Combine(Path.GetTempPath(), "research-input-safety-" + Guid.NewGuid().ToString("N"));
    static readonly long Start = ResearchIndicators.Ns(new DateTime(2024, 12, 2, 0, 0, 0, DateTimeKind.Utc));
    public ResearchInputSafetyTests() => Directory.CreateDirectory(root);
    static ResearchIndicators.Bar Bar(long start) => new(start, 100m, 101m, 99m, 100m, start + 60 * ResearchIndicators.Second);
    static void Seed(ResearchIndicators indicators, long first, int count = 200)
    {
        for (var i = 0; i < count; i++) indicators.Enqueue(Bar(first + i * Width));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void Invalid_bar_cannot_enter_indicator_state(int variant)
    {
        var bar = variant switch
        {
            0 => Bar(Start) with { Start = Start + 1 },
            1 => Bar(Start) with { LastNs = Start + Width },
            2 => Bar(Start) with { LastNs = Start - 1 },
            3 => Bar(Start) with { Open = 102m },
            4 => Bar(Start) with { Close = 98m },
            5 => Bar(Start) with { High = 98m },
            6 => Bar(Start) with { Low = 0m },
            7 => Bar(0),
            _ => new ResearchIndicators.Bar(long.MaxValue / Width * Width, 100m, 101m, 99m, 100m, long.MaxValue / Width * Width)
        };
        Assert.Contains("WARMUP_BAR_INVALID", Assert.Throws<InvalidDataException>(() => new ResearchIndicators("ES20241220").Enqueue(bar)).Message);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Duplicate_or_backward_bar_rejected_before_or_after_application(bool applied)
    {
        var indicators = new ResearchIndicators("ES20241220");
        indicators.Enqueue(Bar(Start));
        if (applied) indicators.At(Start + Width + ResearchIndicators.Second, Start + Width);
        Assert.Throws<InvalidDataException>(() => indicators.Enqueue(Bar(Start)));
        Assert.Throws<InvalidDataException>(() => indicators.Enqueue(Bar(Start - Width)));
    }

    [Fact]
    public void Hand_calculated_constant_cohort_requires_200_bars_and_every_call_checks_availability()
    {
        var indicators = new ResearchIndicators("ES20241220");
        Seed(indicators, Start, 199);
        var end = Start + 199 * Width;
        Assert.Null(indicators.At(end + ResearchIndicators.Second, end));
        indicators.Enqueue(Bar(end)); end += Width;
        Assert.Null(indicators.At(end, end));
        var ready = Assert.IsType<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyIndicatorEvidence>(indicators.At(end + ResearchIndicators.Second, end));
        Assert.Equal(100d, ready.Ema20); Assert.Equal(100d, ready.Ema50); Assert.Equal(100d, ready.Ema200); Assert.Equal(2d, ready.Atr14);
        Assert.Equal(end, ready.BarEndNs); Assert.Equal(end + ResearchIndicators.Second, ready.PublishedNs);
        Assert.Null(indicators.At(end, end));
        Assert.Null(indicators.At(end + ResearchIndicators.Second, end + Width));
        Assert.Equal(ready, indicators.At(end + 2 * ResearchIndicators.Second, end));
    }

    [Fact]
    public void Unscheduled_bar_gap_resets_full_ema_cohort()
    {
        var indicators = new ResearchIndicators("ES20241220"); Seed(indicators, Start);
        var end = Start + 200 * Width;
        Assert.NotNull(indicators.At(end + ResearchIndicators.Second, end));
        indicators.Enqueue(Bar(end + Width));
        Assert.Null(indicators.At(end + 2 * Width + ResearchIndicators.Second, end + 2 * Width));
    }

    [Theory]
    [InlineData(2024, 12, 2, 2024, 12, 2, true)]
    [InlineData(2024, 11, 1, 2024, 11, 3, true)]
    [InlineData(2024, 11, 1, 2024, 11, 1, false)]
    public void Only_production_scheduled_maintenance_or_weekend_gap_preserves_cohort(int y, int m, int d, int ny, int nm, int nd, bool qualified)
    {
        var end = ResearchIndicators.Ns(ResearchIndicators.At(new(y, m, d), 17));
        var next = ResearchIndicators.Ns(ResearchIndicators.At(new(ny, nm, nd), 18));
        var indicators = new ResearchIndicators("ES20241220"); Seed(indicators, end - 200 * Width);
        Assert.NotNull(indicators.At(end + ResearchIndicators.Second, end));
        indicators.Enqueue(Bar(next));
        Assert.Equal(qualified, indicators.At(next + Width + ResearchIndicators.Second, next + Width) is not null);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Warmup_csv_rejects_future_market_evidence_or_wrong_interval_end(bool wrongEnd)
    {
        var path = Path.Combine(root, "warmup.csv");
        string Utc(long ns) => ResearchIndicators.Utc(ns).ToString("O", CultureInfo.InvariantCulture);
        var text = "start,end,open,high,low,close,volume,last\n" + $"{Utc(Start)},{Utc(Start + Width + (wrongEnd ? ResearchIndicators.Second : 0))},100,101,99,100,1,{Utc(Start + (wrongEnd ? ResearchIndicators.Second : Width))}\n";
        File.WriteAllText(path, text);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Contains("WARMUP_BAR_INVALID", Assert.Throws<InvalidDataException>(() => new ResearchIndicators("ES20241220").Warmup(new(path, hash))).Message);
    }

    public static IEnumerable<object[]> BadArguments()
    {
        var config = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "research-config.json"));
        var output = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "research-output"));
        yield return [Array.Empty<string>()];
        yield return [new[] { "--configuration", config }];
        yield return [new[] { "--configuration", config, "--output" }];
        yield return [new[] { "--configuration", "relative.json", "--output", output }];
        yield return [new[] { "--configuration", config, "--output", "relative" }];
        yield return [new[] { "--configuration", config, "--output", output, "--configuration", config }];
        yield return [new[] { "--configuration", config, "--output", output, "--output", output }];
        yield return [new[] { "--configuration", config, "--output", output, "--no-charts", "--no-charts" }];
        yield return [new[] { "--configuration", config, "--output", output, "stray" }];
        yield return [new[] { "--configuration", config, "--output", output, "--unknown" }];
        yield return [new[] { "--configuration", config + "\n", "--output", output }];
    }

    [Theory]
    [MemberData(nameof(BadArguments))]
    public void Cli_rejects_relative_duplicate_missing_unknown_or_stray_arguments(string[] args) => Assert.Throws<ArgumentException>(() => ResearchArguments.Parse(args));

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Cli_accepts_only_the_exact_absolute_owned_contract_in_either_option_order(bool noCharts)
    {
        var config = Path.Combine(root, "configuration.json"); var output = Path.Combine(root, "output");
        var args = new List<string> { "--output", output, "--configuration", config };
        if (noCharts) args.Insert(0, "--no-charts");
        var actual = ResearchArguments.Parse(args.ToArray());
        Assert.Equal(config, actual.ConfigurationPath); Assert.Equal(output, actual.OutputDirectory); Assert.Equal(noCharts, actual.NoCharts);
        Assert.False(File.Exists(config)); Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void Snapshot_failure_does_not_hide_original_failure_or_throw_during_repeated_disposal()
    {
        var path = Path.Combine(root, "snapshot.json"); Directory.CreateDirectory(path);
        var publisher = new SnapshotPublisher(path);
        publisher.Publish(new() { Sequence = 1 });
        Assert.Throws<IOException>(publisher.Finish);
        var original = new InvalidDataException("owning-domain-failure");
        var cleanupReached = false;
        ResearchFailureEvidence.Write(root, new(Guid.NewGuid(), 1, new('a', 64), new('b', 64), new('c', 64)), original, 7,
            publisher.Finish, () => { cleanupReached = true; });
        Assert.True(cleanupReached);
        using var failure = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "failure.json")));
        Assert.Equal("owning-domain-failure", failure.RootElement.GetProperty("error").GetString());
        Assert.Equal(typeof(InvalidDataException).FullName, failure.RootElement.GetProperty("errorType").GetString());
        Assert.Equal(7, failure.RootElement.GetProperty("rows").GetInt64());
        Assert.False(File.Exists(Path.Combine(root, "failure.json.writing")));
        Assert.Null(Record.Exception(publisher.Dispose)); Assert.Null(Record.Exception(publisher.Dispose));
    }

    [Fact]
    public void Snapshot_finish_retains_exact_latest_terminal_value_atomically()
    {
        var path = Path.Combine(root, "snapshot.json");
        using var publisher = new SnapshotPublisher(path);
        publisher.Publish(new() { Sequence = 1, Status = "Running" });
        publisher.Publish(new() { Sequence = 2, Status = "Completed" });
        publisher.Finish(); publisher.Finish();
        using var snapshot = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal(2, snapshot.RootElement.GetProperty("sequence").GetInt64());
        Assert.Equal("Completed", snapshot.RootElement.GetProperty("status").GetString());
        Assert.False(File.Exists(path + ".writing"));
    }

    [Fact]
    public void Unwritable_failure_evidence_cannot_replace_original_failure()
    {
        Directory.CreateDirectory(Path.Combine(root, "failure.json"));
        Assert.Null(Record.Exception(() => ResearchFailureEvidence.Write(root, new(Guid.NewGuid(), 1, "source", "config", "engine"), new InvalidDataException("original"), 1)));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
