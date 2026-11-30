using System.Text.Json;
using static TomasAI.IFM.Research.FuturesItiHmm.Tests.ParameterAndEmissionTests;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class TrainerTests
{
    [Fact]
    public void Standardizer_uses_training_only_population_variance_and_masks()
    {
        IReadOnlyList<IReadOnlyList<HmmObservation>> training = [new HmmObservation[] {
            new(0, continuous: [2, 7, double.NaN], observed: [true, true, false]),
            new(1, continuous: [4, 7, double.NaN], observed: [true, true, false]),
            new(2, continuous: [double.NaN, 7, double.NaN], observed: [false, true, false]) }];
        var transform = HmmStandardizer.Fit(training);
        Near(3, transform.Means[0]); Near(1, transform.Scales[0]);
        Near(7, transform.Means[1]); Near(1e-6, transform.Scales[1]);
        Assert.Equal(new long[] { 2, 3, 0 }, transform.ObservedCounts);
        var future = transform.Transform(new HmmObservation(0, continuous: [103, 7, double.NaN], observed: [true, true, false]));
        Near(100, future.Continuous[0]); Near(0, future.Continuous[1]);
        Assert.True(double.IsNaN(future.Continuous[2])); Assert.False(future.Observed[2]);
        Near(3, transform.Means[0]); // No fit/refit on the scored future value.
        Assert.Throws<NotSupportedException>(() => ((IList<double>)transform.Means)[0] = 0);
        Assert.Throws<ArgumentException>(() => transform.Transform(new HmmObservation(0)));
    }

    [Fact]
    public void Empty_incompatible_or_numerically_invalid_training_data_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit([]));
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit([Array.Empty<HmmObservation>()]));
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit([new HmmObservation[] { new(0), new(1, continuous: [1]) }]));
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit([new HmmObservation[] { new(0), new(1, 0) }]));
        Assert.Throws<HmmNumericalException>(() => HmmStandardizer.Fit([new HmmObservation[] { new(0, continuous: [1e308]), new(0, continuous: [-1e308]) }]));
    }

    [Fact]
    public void Incomplete_seed_rows_fail_all_attempts_without_imputed_measurements()
    {
        var data = new IReadOnlyList<HmmObservation>[] { new HmmObservation[] {
            new(0, continuous: [double.NaN], observed: [false]),
            new(1, continuous: [double.NaN], observed: [false]),
            new(2, continuous: [double.NaN], observed: [false]) } };
        var fit = HmmTrainer.Fit(data);
        Assert.Equal("ModelFitFailed", fit.Status); Assert.Null(fit.Selected); Assert.Null(fit.Model);
        Assert.All(fit.Attempts, attempt => { Assert.Equal(HmmTrainingStatus.InsufficientSeedRows, attempt.Status); Assert.Null(attempt.Model); });
        Assert.Equal(0L, fit.Standardizer.ObservedCounts[0]);
    }

    [Fact]
    public void Max_iterations_never_silently_publishes_an_unconverged_model()
    {
        var data = SyntheticLearningFixture.Generate(73013, 1);
        var fit = HmmTrainer.Fit(data, options: new(MaximumIterations: 1));
        Assert.Null(fit.Model); Assert.Equal("ModelFitFailed", fit.Status);
        Assert.All(fit.Attempts, a => { Assert.Equal(HmmTrainingStatus.MaximumIterations, a.Status); Assert.Null(a.Model); Assert.Equal(2, a.Trace.Count); });
    }

    [Fact]
    public void Five_consecutive_stable_updates_are_required_even_for_a_fixed_point()
    {
        var model = new HmmParameters([1], [[1]], [Enumerable.Repeat(1.0 / 6, 6).ToArray()]);
        IReadOnlyList<IReadOnlyList<HmmObservation>> data = [Enumerable.Range(0, 6).Select(i => new HmmObservation(i)).ToArray()];
        var fit = HmmTrainer.FitInitialized(model, data);
        Assert.Equal(HmmTrainingStatus.Converged, fit.Status); Assert.NotNull(fit.Model);
        Assert.Equal(6, fit.Trace.Count); Assert.Equal(5, fit.Trace[^1].Iteration);
        Assert.All(fit.Trace, row => Near(0, row.MaximumParameterDelta));
        Assert.Equal("ProvidedParameters", fit.RandomAlgorithm);
    }

    [Fact]
    public void Nonfinite_map_prior_and_numerical_overflow_are_failed_attempts()
    {
        var zeroPrior = new HmmParameters([1], [[1]], [[1, 0, 0, 0, 0, 0]]);
        var failed = HmmTrainer.FitInitialized(zeroPrior, [new HmmObservation[] { new(0) }]);
        Assert.Equal(HmmTrainingStatus.NumericalFailure, failed.Status); Assert.Null(failed.Model); Assert.NotNull(failed.Error);
        var gaussian = new HmmParameters([1], [[1]], [Enumerable.Repeat(1.0 / 6, 6).ToArray()], means: [[0]], variances: [[1]]);
        var overflow = HmmTrainer.FitInitialized(gaussian, [new HmmObservation[] { new(0, continuous: [1e308]) }]);
        Assert.Equal(HmmTrainingStatus.NumericalFailure, overflow.Status); Assert.Null(overflow.Model);
    }

    [Fact]
    public void Objective_decrease_guard_rejects_a_controlled_infeasible_warm_start()
    {
        // This deliberately violates the trainer's variance-floor constraint at initialization.
        // Projecting to the required floor reduces J, exercising the defensive rejection branch.
        var initial = new HmmParameters([1], [[1]], [Enumerable.Repeat(1.0 / 6, 6).ToArray()], means: [[0]], variances: [[1e-5]]);
        var fit = HmmTrainer.FitInitialized(initial, [new HmmObservation[] { new(0, continuous: [0]) }]);
        Assert.Equal(HmmTrainingStatus.ObjectiveDecreased, fit.Status); Assert.Null(fit.Model);
        Assert.True(fit.Trace[1].Objective < fit.Trace[0].Objective);
    }

    [Fact]
    public void Training_seed_ties_select_the_smaller_seed_not_input_order()
    {
        IReadOnlyList<IReadOnlyList<HmmObservation>> data = [Enumerable.Range(0, 6).Select(i => new HmmObservation(i)).ToArray()];
        var fit = HmmTrainer.Fit(data, stateCount: 1, seeds: [47, 29, 11]);
        Assert.NotNull(fit.Selected); Assert.Equal(11UL, fit.Selected!.Seed);
        Assert.All(fit.Attempts, attempt => Assert.Equal(HmmTrainingStatus.Converged, attempt.Status));
    }

    [Fact]
    public void Multiseed_training_and_scoring_are_reproducible_and_do_not_refit_on_future()
    {
        var training = SyntheticLearningFixture.Generate(73013, 4);
        var a = HmmTrainer.Fit(training); var b = HmmTrainer.Fit(training);
        Assert.NotNull(a.Model); Assert.NotNull(b.Model);
        Assert.Equal(JsonSerializer.Serialize(SyntheticLearningTests.DefinitionOf(a.Model!)), JsonSerializer.Serialize(SyntheticLearningTests.DefinitionOf(b.Model!)));
        Assert.Equal(JsonSerializer.Serialize(a.Attempts), JsonSerializer.Serialize(b.Attempts));
        foreach (var attempt in a.Attempts)
        {
            Assert.Equal(3, attempt.InitialObservationIndices.Distinct().Count());
            Assert.All(attempt.InitialObservationIndices, index => Assert.InRange(index, 0, 399));
        }
        var before = JsonSerializer.Serialize(SyntheticLearningTests.DefinitionOf(a.Model!));
        var scaling = JsonSerializer.Serialize(a.Standardizer);
        var future = a.Standardizer.Transform(SyntheticLearningFixture.Generate(91009, 1));
        _ = HmmBaumWelch.Score(a.Model!, future);
        Assert.Equal(before, JsonSerializer.Serialize(SyntheticLearningTests.DefinitionOf(a.Model!)));
        Assert.Equal(scaling, JsonSerializer.Serialize(a.Standardizer));
    }

    [Fact]
    public void Seven_dimensional_training_handles_constant_and_masked_columns()
    {
        var raw = SyntheticLearningFixture.Generate(73013, 4);
        var data = raw.Select(segment => (IReadOnlyList<HmmObservation>)segment.Select((observation, t) =>
        {
            var x = observation.Continuous[0];
            var mask = Enumerable.Repeat(true, 7).ToArray(); mask[5] = t % 11 != 0;
            return new HmmObservation(observation.EventSymbol, observation.ContextSymbol,
                [1, x, .5 * x + .01 * Math.Sin(t), Math.Cos(x), .2 * x, mask[5] ? .1 * x : double.NaN, Math.Log(1 + t)], mask);
        }).ToArray()).ToArray();
        var fit = HmmTrainer.Fit(data);
        Assert.NotNull(fit.Model); Assert.Equal(7, fit.Model!.ContinuousDimension);
        Near(1e-6, fit.Standardizer.Scales[0]);
        Assert.InRange(fit.Standardizer.ObservedCounts[5], 1L, 399L);
        for (var i = 0; i < 3; i++) for (var d = 0; d < 7; d++)
            Assert.True(double.IsFinite(fit.Model.Variance(i, d)) && fit.Model.Variance(i, d) >= 1e-4);
        var flat = data.SelectMany(segment => segment).ToArray();
        foreach (var attempt in fit.Attempts)
            foreach (var index in attempt.InitialObservationIndices) Assert.All(flat[index].Observed, Assert.True);
    }

    [Fact]
    public void Invalid_options_and_seed_lists_are_rejected()
    {
        IReadOnlyList<IReadOnlyList<HmmObservation>> data = [new HmmObservation[] { new(0), new(1), new(2) }];
        foreach (var options in new[] { new HmmTrainingOptions(MaximumIterations: 0), new(StableIterations: 0), new(RelativeTolerance: double.NaN), new(MaximumObjectiveDecrease: -1) })
            Assert.Throws<ArgumentException>(() => HmmTrainer.Fit(data, options: options));
        Assert.Throws<ArgumentOutOfRangeException>(() => HmmTrainer.Fit(data, stateCount: 0));
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit(data, seeds: []));
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit(data, seeds: [0]));
        Assert.Throws<ArgumentException>(() => HmmTrainer.Fit(data, seeds: [11, 11]));
    }

    [Fact]
    public void Smoothing_and_em_update_are_equivariant_under_state_permutation()
    {
        var d = Definition.Mixed(); int[] order = [2, 0, 1];
        var other = new Definition(order.Select(i => d.Pi[i]).ToArray(), order.Select(i => order.Select(j => d.A[i][j]).ToArray()).ToArray(),
            order.Select(i => d.E[i]).ToArray(), order.Select(i => d.Q![i]).ToArray(), order.Select(i => d.Means![i]).ToArray(), order.Select(i => d.Variances![i]).ToArray());
        var data = new IReadOnlyList<HmmObservation>[] { new HmmObservation[] { new(0, 0, [.5]), new(5, 1, [.8]), new(1, 3, [-.2]) } };
        var m = d.Model(); var n = other.Model();
        var a = HmmBaumWelch.Maximize(m, HmmBaumWelch.Expectation(m, data)).Model;
        var b = HmmBaumWelch.Maximize(n, HmmBaumWelch.Expectation(n, data)).Model;
        for (var i = 0; i < 3; i++)
        {
            Near(a.Initial(order[i]), b.Initial(i)); Near(a.Mean(order[i], 0), b.Mean(i, 0)); Near(a.Variance(order[i], 0), b.Variance(i, 0));
            for (var j = 0; j < 3; j++) Near(a.Transition(order[i], order[j]), b.Transition(i, j));
            for (var e = 0; e < 6; e++) Near(a.Event(order[i], e), b.Event(i, e));
            for (var c = 0; c < 5; c++) Near(a.Context(order[i], c), b.Context(i, c));
        }
    }
}
