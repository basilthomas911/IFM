namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class ParameterAndEmissionTests
{
    [Fact]
    public void Empty_or_invalid_initial_distribution_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new HmmParameters([], [], []));
        foreach (var pi in new[] { new[] { 0.5, 0.4 }, new[] { -0.1, 1.1 }, new[] { double.NaN, 0.0 }, new[] { double.PositiveInfinity, 0.0 } })
            Assert.Throws<ArgumentException>(() => new HmmParameters(pi, [[1, 0], [0, 1]], [[1, 0, 0, 0, 0, 0], [1, 0, 0, 0, 0, 0]]));
    }

    [Fact]
    public void Matrix_shape_and_normalization_are_validated_without_repairing_input()
    {
        var d = Definition.Categorical();
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, [[1, 0]], d.E));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, [[1], [1]], d.E));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, [[0.8, 0.3], [0.3, 0.7]], d.E));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, [[1, 0, 0, 0, 0], [1, 0, 0, 0, 0]]));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, [[0.5, 0.5], [0.5, 0.5]]));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, [[1, 0, 0, 0, 0], [0.5, 0.6, 0, 0, 0]]));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, [[double.NaN, 0, 0, 0, 0, 0], d.E[1]]));
    }

    [Fact]
    public void Accepted_probability_roundoff_is_removed_without_changing_caller_input()
    {
        double[] initial = [1 - 5e-13];
        var model = new HmmParameters(initial, [[1 - 5e-13]], [[1 - 5e-13, 0, 0, 0, 0, 0]]);
        Assert.Equal(1 - 5e-13, initial[0]);
        Assert.Equal(1, model.Initial(0));
        var step = new HmmForwardFilter(model).Observe(new(0));
        Near(1, step.NextEventProbabilities.Sum(), 1e-12);
        Near(0, step.LogEvidence);
    }

    [Fact]
    public void Gaussian_dimensions_and_finite_parameters_are_required()
    {
        var d = Definition.Categorical();
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, means: [[0], [1]]));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, variances: [[1], [1]]));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, means: [[0], [1, 2]], variances: [[1], [1]]));
        Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, means: [[double.NaN], [1]], variances: [[1], [1]]));
        foreach (var variance in new[] { 0.0, -1, double.NaN, double.PositiveInfinity })
            Assert.Throws<ArgumentException>(() => new HmmParameters(d.Pi, d.A, d.E, means: [[0], [1]], variances: [[variance], [1]]));
    }

    [Fact]
    public void Parameters_and_observations_defensively_copy_caller_arrays()
    {
        var d = Definition.Mixed();
        var model = d.Model();
        d.Pi[0] = 0; d.A[0][0] = 0; d.E[0][0] = 0;
        d.Q![0][0] = 0; d.Means![0][0] = 99; d.Variances![0][0] = 99;
        Assert.Equal(0.5, model.Initial(0)); Assert.Equal(0.8, model.Transition(0, 0));
        Assert.Equal(0.4, model.Event(0, 0)); Assert.Equal(0.5, model.Context(0, 0));
        Assert.Equal(0, model.Mean(0, 0)); Assert.Equal(1, model.Variance(0, 0));
        double[] values = [0.5]; bool[] observed = [true];
        var observation = new HmmObservation(0, 0, values, observed);
        values[0] = 99; observed[0] = false;
        Assert.Equal(0.5, observation.Continuous[0]); Assert.True(observation.Observed[0]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(7)]
    public void Unsupported_model_event_symbols_are_rejected(int value)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new HmmObservation(value));

    [Fact]
    public void Invalid_context_mask_or_observed_nonfinite_value_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HmmObservation(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HmmObservation(0, 5));
        Assert.Throws<ArgumentException>(() => new HmmObservation(0, continuous: [0], observed: []));
        Assert.Throws<ArgumentException>(() => new HmmObservation(0, continuous: [double.NaN]));
        Assert.Throws<ArgumentException>(() => new HmmObservation(0, continuous: [double.PositiveInfinity]));
    }

    [Theory]
    [InlineData(0, 0, 1, 0.3989422804014327)]
    [InlineData(0.5, 0, 1, 0.3520653267642995)]
    [InlineData(0, 0, 0.01, 3.989422804014327)]
    public void Gaussian_density_matches_independent_hand_values(double x, double mean, double variance, double expected)
        => Near(expected, Math.Exp(HmmEmission.LogGaussian(x, mean, variance)));

    [Fact]
    public void Gaussian_uses_numerically_safe_variance_arithmetic()
    {
        var log = HmmEmission.LogGaussian(1e200, 0, 1e300);
        Assert.True(double.IsFinite(log));
        Assert.InRange(log / -5e99, 1 - 1e-12, 1 + 1e-12);
        Assert.True(double.IsFinite(HmmEmission.LogGaussian(0, 0, double.Epsilon)));
        Assert.Throws<HmmNumericalException>(() => HmmEmission.LogGaussian(1e308, 0, 1));
        Assert.Throws<ArgumentException>(() => HmmEmission.LogGaussian(0, 0, 0));
        Assert.Throws<ArgumentException>(() => HmmEmission.LogGaussian(double.NaN, 0, 1));
    }

    [Fact]
    public void Masked_missing_value_is_neutral_but_measured_zero_is_not()
    {
        var model = new HmmParameters([1], [[1]], [[0.5, 0.5, 0, 0, 0, 0]], means: [[0]], variances: [[1]]);
        var missing = HmmEmission.LogLikelihoods(model, new(0, continuous: [double.NaN], observed: [false]))[0];
        var measured = HmmEmission.LogLikelihoods(model, new(0, continuous: [0]))[0];
        Near(Math.Log(0.5), missing);
        Near(Math.Log(0.5 / Math.Sqrt(2 * Math.PI)), measured);
        Assert.NotEqual(missing, measured);
    }

    [Fact]
    public void Unknown_context_is_an_observed_category_not_a_neutral_mask()
    {
        var d = Definition.Mixed();
        var result = HmmEmission.LogLikelihoods(d.Model(), new(0, 4, [0.5]));
        for (var j = 0; j < 3; j++)
            Near(IndependentOracle.Density(d, new(0, 4, [0.5]), j), Math.Exp(result[j]));
        Assert.Throws<ArgumentException>(() => HmmEmission.LogLikelihoods(d.Model(), new(0, continuous: [0.5])));
        Assert.Throws<ArgumentException>(() => HmmEmission.LogLikelihoods(d.Model(), new(0, 0)));
        Assert.Throws<ArgumentException>(() => HmmEmission.LogLikelihoods(Definition.Categorical().Model(), new(0, 0)));
    }

    [Fact]
    public void Continuous_density_can_make_log_evidence_positive()
    {
        var model = new HmmParameters([1], [[1]], [[0.5, 0.5, 0, 0, 0, 0]],
            [[0.5, 0.125, 0.125, 0.125, 0.125]], [[0]], [[0.001]]);
        var step = new HmmForwardFilter(model).Observe(new(0, 0, [0]));
        Assert.True(step.LogEvidence > 0);
        Near(Math.Log(0.25 / Math.Sqrt(2 * Math.PI * 0.001)), step.LogEvidence);
        Near(1, step.Alpha[0]);
    }

    internal static void Near(double expected, double actual, double tolerance = 1e-10)
        => Assert.True(double.IsFinite(actual) && Math.Abs(expected - actual) <= tolerance,
            $"Expected {expected:R}, actual {actual:R}, tolerance {tolerance:R}");
}
