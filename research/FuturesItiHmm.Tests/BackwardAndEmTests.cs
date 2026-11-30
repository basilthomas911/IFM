using static TomasAI.IFM.Research.FuturesItiHmm.Tests.ParameterAndEmissionTests;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class BackwardAndEmTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 7)]
    public void Backward_gamma_and_xi_match_exhaustive_complete_path_oracle(bool context, int dimension)
    {
        var d = context ? Definition.Mixed() : Definition.Categorical();
        if (dimension == 7) d = d with
        {
            Means = Enumerable.Range(0, 3).Select(j => Enumerable.Range(0, 7).Select(k => j * .2 + k * .05).ToArray()).ToArray(),
            Variances = Enumerable.Range(0, 3).Select(_ => Enumerable.Repeat(.8, 7).ToArray()).ToArray()
        };
        var observations = Enumerable.Range(0, 4).Select(t => new HmmObservation(new[] { 0, 5, 1, 4 }[t], context ? t % 5 : null,
            Enumerable.Range(0, dimension).Select(x => t * .3 - x * .1).ToArray(),
            Enumerable.Range(0, dimension).Select(x => t != 2 || x % 2 != 0).ToArray())).ToArray();
        var expected = IndependentOracle.SmoothByEnumeratingCompletePaths(d, observations);
        var actual = HmmSmoother.Infer(d.Model(), observations);
        Near(Math.Log(expected.Likelihood), actual.LogLikelihood);
        for (var t = 0; t < observations.Length; t++)
        {
            var prefix = IndependentOracle.EnumeratePaths(d, observations.Take(t + 1).ToArray());
            for (var i = 0; i < d.Pi.Length; i++)
            {
                Near(expected.Gamma[t][i], actual.Posterior(t, i));
                Near(Math.Log(expected.Gamma[t][i] / prefix.Alpha[i]), actual.LogBackward(t, i));
                if (t == observations.Length - 1) continue;
                for (var j = 0; j < d.Pi.Length; j++) Near(expected.Xi[t][i][j], actual.TransitionPosterior(t, i, j));
                Near(actual.Posterior(t, i), Enumerable.Range(0, d.Pi.Length).Sum(j => actual.TransitionPosterior(t, i, j)));
                Near(actual.Posterior(t + 1, i), Enumerable.Range(0, d.Pi.Length).Sum(j => actual.TransitionPosterior(t, j, i)));
            }
            Near(1, Enumerable.Range(0, d.Pi.Length).Sum(i => actual.Posterior(t, i)), 1e-12);
        }
    }

    [Fact]
    public void Future_changes_smoothing_but_never_the_filtered_prefix()
    {
        var model = Definition.Mixed().Model();
        var a = HmmSmoother.Infer(model, [new(0, 0, [.5]), new(5, 0, [.8])]);
        var b = HmmSmoother.Infer(model, [new(0, 0, [.5]), new(1, 1, [3])]);
        for (var i = 0; i < 3; i++) Near(a.Forward[0].Alpha[i], b.Forward[0].Alpha[i]);
        Assert.True(Math.Abs(a.Posterior(0, 0) - b.Posterior(0, 0)) > .001);
    }

    [Fact]
    public void Zeros_and_impossible_future_states_are_handled_without_nan()
    {
        var model = new HmmParameters([1, 0], [[0, 1], [1, 0]], [[1, 0, 0, 0, 0, 0], [.5, .5, 0, 0, 0, 0]]);
        var posterior = HmmSmoother.Infer(model, [new(0), new(1), new(0)]);
        for (var t = 0; t < 3; t++) for (var i = 0; i < 2; i++) Near(i == t % 2 ? 1 : 0, posterior.Posterior(t, i));
        Near(1, posterior.TransitionPosterior(0, 0, 1));
        Assert.Throws<HmmNumericalException>(() => HmmSmoother.Infer(model, [new(0), new(2)]));
    }

    [Fact]
    public void Long_segment_backward_is_finite_when_raw_products_underflow()
    {
        var model = new HmmParameters([1], [[1]], [[.01, .99, 0, 0, 0, 0]]);
        var result = HmmSmoother.Infer(model, Enumerable.Range(0, 10000).Select(_ => new HmmObservation(0)).ToArray());
        Near(10000 * Math.Log(.01), result.LogLikelihood, 1e-7);
        Near(0, result.LogBackward(0, 0)); Near(1, result.Posterior(5000, 0)); Near(1, result.TransitionPosterior(5000, 0, 0));
    }

    [Fact]
    public void Expected_counts_and_all_m_step_parameters_match_independent_two_pass_calculation()
    {
        var d = Definition.Mixed() with { Means = [[0, 2], [1, 3], [-1, 4]], Variances = [[1, 2], [1, 2], [1, 2]] };
        IReadOnlyList<IReadOnlyList<HmmObservation>> segments = [
            new HmmObservation[] { new(0, 0, [.5, 2]), new(5, 1, [.8, double.NaN], [true, false]), new(2, 2, [-.2, 4]) },
            new HmmObservation[] { new(1, 4, [1.5, 3]) }];
        var model = d.Model(); var counts = HmmBaumWelch.Expectation(model, segments);
        var actual = HmmBaumWelch.Maximize(model, counts).Model;
        var posteriors = segments.Select(s => IndependentOracle.SmoothByEnumeratingCompletePaths(d, s)).ToArray();
        Near(segments.Select((s, r) => Math.Log(posteriors[r].Likelihood)).Sum(), counts.LogLikelihood);
        Assert.Equal(2, counts.SegmentCount); Assert.Equal(4L, counts.ObservationCount);
        for (var i = 0; i < 3; i++)
        {
            var occupancy = posteriors.Sum(p => p.Gamma.Sum(row => row[i]));
            Near(occupancy, counts.Occupancy(i));
            Near(posteriors.Average(p => p.Gamma[0][i]), actual.Initial(i));
            var transitions = posteriors.Sum(p => p.Xi.Sum(rows => rows[i].Sum()));
            for (var j = 0; j < 3; j++)
            {
                var count = posteriors.Sum(p => p.Xi.Sum(rows => rows[i][j]));
                Near(count, counts.TransitionCount(i, j)); Near((count + 1) / (transitions + 3), actual.Transition(i, j));
            }
            for (var e = 0; e < 6; e++)
            {
                var count = segments.Select((s, r) => s.Select((o, t) => o.EventSymbol == e ? posteriors[r].Gamma[t][i] : 0).Sum()).Sum();
                Near(count, counts.EventCount(i, e)); Near((count + 1) / (occupancy + 6), actual.Event(i, e));
            }
            for (var c = 0; c < 5; c++)
            {
                var count = segments.Select((s, r) => s.Select((o, t) => o.ContextSymbol == c ? posteriors[r].Gamma[t][i] : 0).Sum()).Sum();
                Near(count, counts.ContextCount(i, c)); Near((count + 1) / (occupancy + 5), actual.Context(i, c));
            }
            for (var column = 0; column < 2; column++)
            {
                var w = segments.Select((s, r) => s.Select((o, t) => o.Observed[column] ? posteriors[r].Gamma[t][i] : 0).Sum()).Sum();
                var sum = segments.Select((s, r) => s.Select((o, t) => o.Observed[column] ? posteriors[r].Gamma[t][i] * o.Continuous[column] : 0).Sum()).Sum();
                var mean = sum / w;
                var m2 = segments.Select((s, r) => s.Select((o, t) => o.Observed[column] ? posteriors[r].Gamma[t][i] * Math.Pow(o.Continuous[column] - mean, 2) : 0).Sum()).Sum();
                Near(w, counts.ObservedWeight(i, column)); Near(mean, actual.Mean(i, column));
                Near(m2, counts.CenteredSumSquares(i, column)); Near(Math.Max(1e-4, m2 / w), actual.Variance(i, column));
            }
        }
        Near(2, Enumerable.Range(0, 3).Sum(i => Enumerable.Range(0, 3).Sum(j => counts.TransitionCount(i, j))));
        var nextCounts = HmmBaumWelch.Expectation(actual, segments);
        Assert.True(HmmBaumWelch.Objective(actual, nextCounts.LogLikelihood) >= HmmBaumWelch.Objective(model, counts.LogLikelihood) - 1e-10);
        Assert.Throws<ArgumentException>(() => HmmBaumWelch.Maximize(d.Model(), counts));
    }

    [Fact]
    public void Map_objective_matches_independent_literal_priors_and_does_not_penalize_pi()
    {
        var d = Definition.Mixed();
        const double likelihood = -7.25;
        var expected = likelihood;
        foreach (var row in d.A.Concat(d.E).Concat(d.Q!)) foreach (var p in row) expected += Math.Log(p);
        Near(expected, HmmBaumWelch.Objective(d.Model(), likelihood));
        var differentPi = d with { Pi = [0, 1, 0] };
        Near(expected, HmmBaumWelch.Objective(differentPi.Model(), likelihood));
    }

    [Fact]
    public void One_event_segments_create_no_cross_boundary_transition_and_pi_is_segment_weighted()
    {
        var model = Definition.Categorical().Model();
        IReadOnlyList<IReadOnlyList<HmmObservation>> segments = [new HmmObservation[] { new(0) }, new HmmObservation[] { new(1) }];
        var counts = HmmBaumWelch.Expectation(model, segments); var next = HmmBaumWelch.Maximize(model, counts).Model;
        Near((15.0 / 17 + 1.0 / 3) / 2, next.Initial(0));
        for (var i = 0; i < 2; i++) for (var j = 0; j < 2; j++) { Near(0, counts.TransitionCount(i, j)); Near(.5, next.Transition(i, j)); }
        Near(HmmBaumWelch.Score(model, segments), counts.LogLikelihood);
        Assert.Throws<ArgumentException>(() => HmmSmoother.Infer(model, []));
        Assert.Throws<ArgumentException>(() => HmmBaumWelch.Expectation(model, []));
        Assert.Throws<ArgumentException>(() => HmmBaumWelch.Score(model, [Array.Empty<HmmObservation>()]));
    }

    [Fact]
    public void Unobserved_dimension_and_unoccupied_state_retain_prior_parameters_with_diagnostics()
    {
        var model = new HmmParameters([1, 0], [[1, 0], [0, 1]],
            [Enumerable.Repeat(1.0 / 6, 6).ToArray(), Enumerable.Repeat(1.0 / 6, 6).ToArray()],
            means: [[3, 4], [5, 6]], variances: [[1, 2], [3, 4]]);
        IReadOnlyList<IReadOnlyList<HmmObservation>> data = [new HmmObservation[] { new(0, continuous: [7, double.NaN], observed: [true, false]) }];
        var counts = HmmBaumWelch.Expectation(model, data); var update = HmmBaumWelch.Maximize(model, counts);
        Near(7, update.Model.Mean(0, 0)); Near(1e-4, update.Model.Variance(0, 0));
        Near(4, update.Model.Mean(0, 1)); Near(2, update.Model.Variance(0, 1));
        Near(5, update.Model.Mean(1, 0)); Near(3, update.Model.Variance(1, 0));
        Assert.Equal(3, update.UnobservedDimensions.Count); Assert.Equal(1, update.VarianceFloorHits);
        Near(0, counts.Occupancy(1)); Near(1.0 / 6, update.Model.Event(1, 0));
    }

    [Fact]
    public void Variance_uses_updated_mean_not_old_mean()
    {
        var model = new HmmParameters([1], [[1]], [Enumerable.Repeat(1.0 / 6, 6).ToArray()], means: [[99]], variances: [[9]]);
        var data = new IReadOnlyList<HmmObservation>[] { new HmmObservation[] { new(0, continuous: [2]), new(0, continuous: [4]) } };
        var next = HmmBaumWelch.Maximize(model, HmmBaumWelch.Expectation(model, data)).Model;
        Near(3, next.Mean(0, 0)); Near(1, next.Variance(0, 0));
    }
}
