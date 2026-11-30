using static TomasAI.IFM.Research.FuturesItiHmm.Tests.ParameterAndEmissionTests;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class ForwardTests
{
    [Fact]
    public void Original_categorical_fixture_matches_exact_fractions()
    {
        var step = new HmmForwardFilter(Definition.Categorical().Model()).Observe(new(0));
        Vector([15.0 / 17, 2.0 / 17], step.Alpha);
        Vector(new[] { 337, 129, 107, 96, 96, 85 }.Select(x => x / 850.0).ToArray(), step.NextEventProbabilities);
        Near(Math.Log(0.34), step.SequenceLogLikelihood);
        Vector([0.6, 0.4], step.Prior);
    }

    [Fact]
    public void Three_state_mixed_fixture_matches_documented_intermediates()
    {
        var filter = new HmmForwardFilter(Definition.Mixed().Model());
        var first = filter.Observe(new(0, 0, [0.5]));
        Vector([0.0704130653528599, 0.02112391960585797, 0.0025903519133178353], first.LogEmission.Select(Math.Exp).ToArray());
        Vector([0.8370195831692924, 0.1506635249704726, 0.012316891860234918], first.Alpha);
        Near(Math.Log(0.04206177894085091), first.LogEvidence);
        var second = filter.Observe(new(5, 0, [0.8]));
        Vector([0.6934468844670283, 0.24101395957529528, 0.06553915595767633], second.Prior);
        Vector([0.920379194139553, 0.07772426765538777, 0.0018965382050591033], second.Alpha);
        Near(Math.Log(0.054566016376182476), second.LogEvidence);
        Near(first.LogEvidence + second.LogEvidence, second.SequenceLogLikelihood);
        var third = filter.Observe(new(5, 3, [-0.2]));
        Vector([0.9325675556884085, 0.05114498521143712, 0.016287459100154333], third.Alpha);
        Assert.Equal(3L, third.ObservationCount);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(3, 7)]
    public void Every_prefix_matches_independent_exhaustive_path_enumeration(int states, int dimensions)
    {
        var d = CreateModel(states, dimensions);
        var observations = Observations(dimensions, d.Q is not null);
        var filter = new HmmForwardFilter(d.Model());
        for (var t = 0; t < observations.Length; t++)
        {
            var step = filter.Observe(observations[t]);
            var oracle = IndependentOracle.EnumeratePaths(d, observations.Take(t + 1).ToArray());
            Near(Math.Log(oracle.Likelihood), step.SequenceLogLikelihood);
            Vector(oracle.Alpha, step.Alpha);
            Vector(oracle.NextEvent, step.NextEventProbabilities);
            Near(1, step.Alpha.Sum(), 1e-12);
            Near(1, step.NextEventProbabilities.Sum(), 1e-12);
        }
    }

    [Fact]
    public void Log_forward_matches_independent_scaled_reference_over_varied_sequence()
    {
        var d = Definition.Mixed();
        var observations = Enumerable.Range(0, 2000).Select(t => new HmmObservation(t % 6, t % 5, [Math.Sin(t * 0.2)])).ToArray();
        var reference = IndependentOracle.Scaled(d, observations);
        var filter = new HmmForwardFilter(d.Model());
        HmmForwardStep? last = null;
        foreach (var observation in observations) last = filter.Observe(observation);
        Near(reference.LogLikelihood, last!.SequenceLogLikelihood, 1e-7);
        Vector(reference.Alpha, last.Alpha);
    }

    [Fact]
    public void Long_sequence_stays_finite_after_raw_likelihood_underflows()
    {
        var model = new HmmParameters([1], [[1]], [[0.01, 0.99, 0, 0, 0, 0]]);
        var filter = new HmmForwardFilter(model);
        var raw = 1.0;
        HmmForwardStep? last = null;
        for (var i = 0; i < 10000; i++) { raw *= 0.01; last = filter.Observe(new(0)); }
        Assert.Equal(0, raw);
        Near(10000 * Math.Log(0.01), last!.SequenceLogLikelihood, 1e-7);
        Vector([1], last.Alpha);
        Vector([0.01, 0.99, 0, 0, 0, 0], last.NextEventProbabilities);
    }

    [Fact]
    public void Large_common_log_density_cancels_without_corrupting_posterior_normalization()
    {
        var d = Definition.Categorical();
        var mixed = new HmmParameters(d.Pi, d.A, d.E, means: [[0], [0]], variances: [[1], [1]]);
        var filter = new HmmForwardFilter(mixed);
        var categorical = new HmmForwardFilter(d.Model());
        for (var i = 0; i < 20; i++)
        {
            var actual = filter.Observe(new(0, continuous: [100]));
            var expected = categorical.Observe(new(0));
            Vector(expected.Alpha, actual.Alpha);
            Near(1, actual.Alpha.Sum(), 1e-12);
            Near(1, actual.NextEventProbabilities.Sum(), 1e-12);
        }
    }

    [Fact]
    public void Zero_initial_or_transition_probabilities_are_valid_and_remain_in_log_space()
    {
        var model = new HmmParameters([1, 0], [[0, 1], [1, 0]], [[1, 0, 0, 0, 0, 0], [0.5, 0.5, 0, 0, 0, 0]]);
        var filter = new HmmForwardFilter(model);
        Vector([1, 0], filter.Observe(new(0)).Alpha);
        Vector([0, 1], filter.Observe(new(1)).Alpha);
        Vector([1, 0], filter.Observe(new(0)).Alpha);
    }

    [Fact]
    public void Impossible_observation_does_not_advance_filter_or_invent_a_forecast()
    {
        var model = new HmmParameters([1], [[1]], [[1, 0, 0, 0, 0, 0]]);
        var filter = new HmmForwardFilter(model);
        filter.Observe(new(0));
        var ex = Assert.Throws<HmmNumericalException>(() => filter.Observe(new(1)));
        Assert.Equal("ModelNumericalFailure", ex.Code);
        Assert.Equal(1L, filter.ObservationCount);
        Near(0, filter.SequenceLogLikelihood);
        Assert.Equal(2L, filter.Observe(new(0)).ObservationCount);
    }

    [Fact]
    public void Invalid_dimensions_or_numerical_overflow_leave_previous_state_unchanged()
    {
        var filter = new HmmForwardFilter(Definition.Mixed().Model());
        var first = filter.Observe(new(0, 0, [0.5]));
        Assert.Throws<ArgumentException>(() => filter.Observe(new(0, 0, [0.5, 0.8])));
        Assert.Throws<HmmNumericalException>(() => filter.Observe(new(0, 0, [1e308])));
        Assert.Equal(1L, filter.ObservationCount);
        Near(first.SequenceLogLikelihood, filter.SequenceLogLikelihood);
        var control = new HmmForwardFilter(Definition.Mixed().Model());
        control.Observe(new(0, 0, [0.5]));
        Vector(control.Observe(new(5, 0, [0.8])).Alpha, filter.Observe(new(5, 0, [0.8])).Alpha);
    }

    [Fact]
    public void Sequence_likelihood_overflow_is_explicit_and_transactional()
    {
        var filter = new HmmForwardFilter(new([1], [[1]], [[1, 0, 0, 0, 0, 0]], means: [[0]], variances: [[1]]));
        for (var i = 0; i < 3; i++) filter.Observe(new(0, continuous: [1e154]));
        var old = filter.SequenceLogLikelihood;
        Assert.Throws<HmmNumericalException>(() => filter.Observe(new(0, continuous: [1e154])));
        Assert.Equal(3L, filter.ObservationCount);
        Assert.Equal(old, filter.SequenceLogLikelihood);
    }

    [Fact]
    public void Reset_starts_a_new_segment_from_pi_without_previous_evidence()
    {
        var d = Definition.Mixed(); var filter = new HmmForwardFilter(d.Model());
        filter.Observe(new(0, 0, [0.5])); filter.Observe(new(5, 0, [0.8]));
        filter.Reset();
        Assert.Equal(0L, filter.ObservationCount); Near(0, filter.SequenceLogLikelihood);
        var after = filter.Observe(new(5, 3, [-0.2]));
        var fresh = new HmmForwardFilter(d.Model()).Observe(new(5, 3, [-0.2]));
        Vector(d.Pi, after.Prior); Vector(fresh.Alpha, after.Alpha);
        Near(fresh.SequenceLogLikelihood, after.SequenceLogLikelihood);
    }

    [Fact]
    public void Subsequent_and_repeated_events_including_extension_modes_are_not_silently_skipped()
    {
        var filter = new HmmForwardFilter(Definition.Categorical().Model());
        foreach (var e in new[] { 0, 3, 3, 4, 5, 0 }) filter.Observe(new(e));
        Assert.Equal(6L, filter.ObservationCount);
    }

    [Fact]
    public void State_permutation_preserves_likelihood_and_event_forecast()
    {
        var d = Definition.Mixed(); int[] permutation = [2, 0, 1];
        var permuted = new Definition(permutation.Select(i => d.Pi[i]).ToArray(),
            permutation.Select(i => permutation.Select(j => d.A[i][j]).ToArray()).ToArray(),
            permutation.Select(i => d.E[i]).ToArray(), permutation.Select(i => d.Q![i]).ToArray(),
            permutation.Select(i => d.Means![i]).ToArray(), permutation.Select(i => d.Variances![i]).ToArray());
        var original = new HmmForwardFilter(d.Model()); var other = new HmmForwardFilter(permuted.Model());
        foreach (var observation in Observations(1, true))
        {
            var a = original.Observe(observation); var b = other.Observe(observation);
            Near(a.SequenceLogLikelihood, b.SequenceLogLikelihood);
            Vector(a.NextEventProbabilities, b.NextEventProbabilities);
            Vector(permutation.Select(i => a.Alpha[i]).ToArray(), b.Alpha);
        }
    }

    [Fact]
    public void Old_snapshots_are_read_only_and_are_not_changed_by_later_observations()
    {
        var filter = new HmmForwardFilter(Definition.Mixed().Model());
        var first = filter.Observe(new(0, 0, [0.5])); var saved = first.Alpha.ToArray();
        Assert.Throws<NotSupportedException>(() => ((IList<double>)first.Alpha)[0] = 0);
        filter.Observe(new(5, 0, [0.8])); filter.Reset();
        Vector(saved, first.Alpha);
    }

    static Definition CreateModel(int states, int dimensions)
    {
        if (states == 2) return Definition.Categorical();
        var d = Definition.Mixed();
        return d with
        {
            Means = Enumerable.Range(0, states).Select(j => Enumerable.Range(0, dimensions).Select(k => j * 0.3 + k * 0.1).ToArray()).ToArray(),
            Variances = Enumerable.Range(0, states).Select(_ => Enumerable.Range(0, dimensions).Select(k => 0.5 + k * 0.1).ToArray()).ToArray()
        };
    }

    static HmmObservation[] Observations(int dimensions, bool context)
        => Enumerable.Range(0, 4).Select(t => new HmmObservation(new[] { 0, 5, 3, 4 }[t], context ? t % 5 : null,
            Enumerable.Range(0, dimensions).Select(d => t * 0.2 - d * 0.1).ToArray(),
            Enumerable.Range(0, dimensions).Select(d => t != 1 || d % 3 != 0).ToArray())).ToArray();

    static void Vector(IReadOnlyList<double> expected, IReadOnlyList<double> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++) Near(expected[i], actual[i]);
    }
}
