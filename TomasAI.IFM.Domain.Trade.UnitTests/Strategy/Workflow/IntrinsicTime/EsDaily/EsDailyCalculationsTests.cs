using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyCalculationsTests
{
    static readonly Golden Cases = JsonSerializer.Deserialize<Golden>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "EsDaily", "core-golden.json")))!;

    [Fact]
    public void Every_frozen_four_year_H2_decision_matches_independent_Python_reference()
    {
        Assert.Equal(934, Cases.PressureCases.Length);
        foreach (var c in Cases.PressureCases) Assert.Equal(c.Expected, EsDailyCalculations.FailureConditionedPressure(c.Input));
    }

    [Fact]
    public void Every_original_clock_morning_guard_choice_matches_independent_Python_reference()
    {
        Assert.Equal(925, Cases.GuardCases.Length);
        foreach (var c in Cases.GuardCases) Assert.Equal(c.Expected, EsDailyCalculations.MorningFraction(c.Features, c.Cutoffs, c.First15Downside));
    }

    [Fact]
    public void Every_six_month_fold_quantile_matches_numpy_without_retraining()
    {
        Assert.Equal(360, Cases.QuantileCases.Length);
        foreach (var c in Cases.QuantileCases) Assert.Equal(c.Expected, EsDailyCalculations.LinearQuantile(c.Values, c.Quantile), 12);
    }

    [Theory]
    [InlineData(1, 1, .10, false)]
    [InlineData(-1, -1, .10, false)]
    [InlineData(1, -1, .50, false)]
    [InlineData(1, -1, .499, true)]
    [InlineData(1, 1, .101, true)]
    public void Failure_activity_and_efficiency_boundaries_are_inclusive(int wave, int trade, double efficiency, bool keep)
        => Assert.Equal(keep, EsDailyCalculations.FailureConditionedPressure(new(wave, trade, true, true, 1, efficiency, .5)).Keep);

    [Fact]
    public void Missing_history_preserves_baseline_while_nonfinite_guard_inputs_fail()
    {
        Assert.Equal(new(true, "BaselineFallbackMissingContext"), EsDailyCalculations.FailureConditionedPressure(new(1, 1, true, false, 1, 0, null)));
        Assert.Throws<ArgumentException>(() => EsDailyCalculations.LinearQuantile([double.NaN], .4));
        Assert.Throws<ArgumentException>(() => EsDailyCalculations.MorningFraction(new(double.NaN, 0, 0, 0), new(1, 0, 0, 0, 0), null));
    }

    public sealed record Golden(PressureCase[] PressureCases, GuardCase[] GuardCases, QuantileCase[] QuantileCases);
    public sealed record PressureCase(EsDailyPressureInput Input, EsDailyEligibility Expected);
    public sealed record GuardCase(EsDailyGuardFeatures Features, EsDailyGuardCutoffs Cutoffs, double? First15Downside, decimal? Expected);
    public sealed record QuantileCase(double[] Values, double Quantile, double Expected);
}
