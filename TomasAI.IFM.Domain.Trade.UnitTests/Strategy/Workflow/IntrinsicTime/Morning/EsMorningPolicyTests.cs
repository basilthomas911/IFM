using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;
using Xunit;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

public sealed class EsMorningPolicyTests
{
    static string Fixtures => Path.Combine(AppContext.BaseDirectory, "Fixtures", "EsMorning");

    [Fact]
    public void All_95_frozen_forward_decisions_and_hashes_match_independent_python_pipeline()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Fixtures, "manifest.json")));
        var artifacts = manifest.RootElement.GetProperty("Artifacts").EnumerateArray().ToDictionary(
            x => x.GetProperty("File").GetString()!, x => x.GetProperty("Sha256").GetString()!);
        var bytes = File.ReadAllBytes(Path.Combine(Fixtures, "golden-decisions.json"));
        Assert.Equal(manifest.RootElement.GetProperty("GoldenSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        using var golden = JsonDocument.Parse(bytes);
        var rejected = 0; var count = 0;
        foreach (var row in golden.RootElement.EnumerateArray())
        {
            var name = row.GetProperty("Artifact").GetString()!;
            var model = EsMorningRiskModel.Read(File.ReadAllBytes(Path.Combine(Fixtures, name)), artifacts[name]);
            var values = row.GetProperty("Features").EnumerateArray().Select(x => (double?)x.GetDouble()).ToArray();
            var score = model.Score(values, DateOnly.Parse(row.GetProperty("Date").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.InRange(Math.Abs(score.RiskScore - row.GetProperty("Probability").GetDouble()), 0, 1e-12);
            Assert.Equal(row.GetProperty("Accepted").GetBoolean(), score.Accepted);
            Assert.True(row.GetProperty("SignalRow").GetInt64() < row.GetProperty("EntryRow").GetInt64());
            Assert.True(row.GetProperty("SignalNs").GetInt64() <= row.GetProperty("EntryNs").GetInt64());
            count++; if (!score.Accepted) rejected++;
        }
        Assert.Equal(95, count); Assert.Equal(15, rejected); Assert.Equal(6, artifacts.Count);
    }

    static (byte[] Bytes, string Hash) Artifact(Action<JsonObject>? change = null)
    {
        var node = JsonNode.Parse(File.ReadAllBytes(Path.Combine(Fixtures, "2026-10-risk-model.json")))!.AsObject();
        change?.Invoke(node);
        var bytes = System.Text.Encoding.UTF8.GetBytes(node.ToJsonString());
        return (bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    [Fact]
    public void Artifact_integrity_schema_order_scaling_and_training_leakage_are_rejected()
    {
        var a = Artifact();
        Assert.Throws<InvalidDataException>(() => EsMorningRiskModel.Read(a.Bytes, new string('0', 64)));
        foreach (Action<JsonObject> mutation in new Action<JsonObject>[] {
            n => n["Schema"] = "unknown", n => n["Features"]![0] = "vwap_distance",
            n => n["Scales"]![0] = 0, n => n["TrainEnd"] = "2026-10-01",
            n => n["TrainCount"] = 1, n => n["PositiveClass"] = "Win" })
        {
            var bad = Artifact(mutation);
            Assert.ThrowsAny<Exception>(() => EsMorningRiskModel.Read(bad.Bytes, bad.Hash));
        }
    }

    [Fact]
    public void Scores_require_correct_forward_month_and_finite_ordered_features()
    {
        var a = Artifact();var model = EsMorningRiskModel.Read(a.Bytes, a.Hash);
        double?[] x = [1, .5, .1, 0, -.2, .01];
        Assert.Throws<InvalidOperationException>(() => model.Score(x, new(2026, 9, 30)));
        Assert.Throws<InvalidOperationException>(() => model.Score(x, new(2026, 11, 1)));
        Assert.Throws<ArgumentException>(() => model.Score([1], new(2026, 10, 1)));
        Assert.Throws<ArgumentException>(() => model.Score([double.NaN, .5, .1, 0, -.2, .01], new(2026, 10, 1)));
    }

    [Theory]
    [InlineData(0, .5, true)]
    [InlineData(1000, 1, false)]
    [InlineData(-1000, 0, true)]
    public void Sigmoid_is_stable_and_accepts_exact_cutoff_ties(double intercept, double expected, bool accepted)
    {
        var a = Artifact(n => { n["Intercept"] = intercept; n["Cutoff"] = .5;
            for (var i = 0; i < 6; i++) n["Coefficients"]![i] = 0; });
        var score = EsMorningRiskModel.Read(a.Bytes, a.Hash).Score([null, null, null, null, null, null], new(2026, 10, 1));
        Assert.Equal(expected, score.RiskScore); Assert.Equal(accepted, score.Accepted);
    }

    [Theory]
    [InlineData(EsMorningCandidate.Bullish, 10, 102.25, false)]
    [InlineData(EsMorningCandidate.Bullish, 10, 102.5, true)]
    [InlineData(EsMorningCandidate.Bearish, 15, 92.75, false)]
    [InlineData(EsMorningCandidate.Bearish, 15, 92.5, true)]
    public void Entry_comparisons_are_inclusive_and_asymmetric(EsMorningCandidate candidate, decimal threshold, decimal price, bool expected)
        => Assert.Equal(expected, EsMorningPolicy.Crossed(candidate, 100, threshold, price));

    [Fact]
    public void Threshold_floor_and_fill_based_trails_are_not_mirrored_or_tightened()
    {
        Assert.Equal(10, EsMorningPolicy.Threshold(EsMorningCandidate.Bullish, 7));
        Assert.Equal(17.41m, EsMorningPolicy.Threshold(EsMorningCandidate.Bullish, 17.41m));
        Assert.Equal(15, EsMorningPolicy.Threshold(EsMorningCandidate.Bearish, 0));
        Assert.Equal(17.5m, EsMorningPolicy.TrailDistance(EsMorningCandidate.Bullish, 17.41m, 105, 118));
        Assert.Equal(5.25m, EsMorningPolicy.TrailDistance(EsMorningCandidate.Bearish, 15, 92.5m, 87.4m));
        Assert.Throws<ArgumentException>(() => EsMorningPolicy.TrailDistance(EsMorningCandidate.Bearish, 15, 87.25m, 87.4m));
    }

    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(49966, 1, 1)]
    [InlineData(99999.99, 2, 1)]
    [InlineData(100000, 2, 2)]
    [InlineData(150000, 1, 1)]
    public void Allocation_is_a_cap_and_does_not_stop_at_the_first_small_loss(decimal equity, int configuredCap, int expected)
        => Assert.Equal(expected, EsMorningPolicy.AllocationCap(equity, configuredCap));

    [Fact]
    public void Completed_bar_is_available_one_second_after_end_including_exact_boundary()
    {
        var end = new DateTime(2026, 10, 1, 13, 35, 0, DateTimeKind.Utc);
        Assert.Equal(end.AddMinutes(-5), EsMorningPolicy.AvailableBarEnd(end));
        Assert.Equal(end.AddMinutes(-5), EsMorningPolicy.AvailableBarEnd(end.AddSeconds(1).AddTicks(-1)));
        Assert.Equal(end, EsMorningPolicy.AvailableBarEnd(end.AddSeconds(1)));
        Assert.Throws<ArgumentException>(() => EsMorningPolicy.AvailableBarEnd(DateTime.SpecifyKind(end, DateTimeKind.Unspecified)));
    }

    [Theory]
    [InlineData(2026, 10, 1, 13, 29, false)]
    [InlineData(2026, 10, 1, 13, 30, true)]
    [InlineData(2026, 10, 1, 15, 0, false)]
    [InlineData(2026, 12, 1, 14, 30, true)]
    [InlineData(2026, 12, 1, 16, 0, false)]
    [InlineData(2026, 10, 3, 13, 30, false)]
    public void Morning_window_uses_eastern_time_and_daylight_saving(int y, int m, int d, int h, int min, bool expected)
        => Assert.Equal(expected, EsMorningPolicy.EntryAllowed(new(y, m, d, h, min, 0, DateTimeKind.Utc)));
}
