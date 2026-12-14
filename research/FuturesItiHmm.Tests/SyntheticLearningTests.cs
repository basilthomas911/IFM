using System.Text.Json;
using Xunit.Abstractions;
using static TomasAI.IFM.Research.FuturesItiHmm.Tests.ParameterAndEmissionTests;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class SyntheticLearningTests(ITestOutputHelper output)
{
    [Fact]
    public void Frozen_unseen_sequences_beat_both_untrained_and_no_memory_comparators()
    {
        var training = SyntheticLearningFixture.Generate(73013, 40);
        var heldOut = SyntheticLearningFixture.Generate(91009, 20);
        var trainingHash = SyntheticLearningFixture.Hash(training); var heldOutHash = SyntheticLearningFixture.Hash(heldOut);
        Assert.Equal("e162ac0982d850dfe7a55c58d74508a94d5edda4c9b7c2c5d5760a430e5a6634", trainingHash);
        Assert.Equal("049b1e7f55509feda9342beba626cea353f237c28a41dcc7b7b0383b5272d844", heldOutHash);
        var evidence = EvidenceDirectory();
        // Pin actual input files before fitting. Neither hidden states nor held-out data enter Fit.
        File.WriteAllText(Path.Combine(evidence, "synthetic-training-input.json"), JsonSerializer.Serialize(new { StateCount = 3, Segments = training }));
        File.WriteAllText(Path.Combine(evidence, "synthetic-heldout-input.json"), JsonSerializer.Serialize(new { StateCount = 3, Segments = heldOut }));
        var result = HmmTrainer.Fit(training);
        foreach (var attempt in result.Attempts)
            output.WriteLine($"seed={attempt.Seed} status={attempt.Status} iterations={attempt.Trace.Count - 1} objective={attempt.Trace.LastOrDefault()?.Objective:R} error={attempt.Error}");
        File.WriteAllText(Path.Combine(evidence, "synthetic-attempts.json"), JsonSerializer.Serialize(new { result.Status, result.Options, result.Attempts }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.NotNull(result.Selected); Assert.NotNull(result.Model);
        var model = result.Model!;
        Assert.Equal(4000L, result.ObservationCount);
        Assert.Equal(new ulong[] { 11, 29, 47 }, result.Attempts.Select(attempt => attempt.Seed));
        Assert.Equal(3, model.StateCount); Assert.Equal(1, model.ContinuousDimension);
        var standardizedTraining = result.Standardizer.Transform(training);
        var standardizedHeldOut = result.Standardizer.Transform(heldOut);
        var counts = HmmBaumWelch.Expectation(model, standardizedTraining);
        var omega = Enumerable.Range(0, 3).Select(i => (counts.Occupancy(i) + 1) / 4003.0).ToArray();
        var fitted = DefinitionOf(model);
        var memoryless = fitted with { Pi = omega, A = Enumerable.Range(0, 3).Select(_ => omega.ToArray()).ToArray() };
        var untrained = new Definition(Enumerable.Repeat(1.0 / 3, 3).ToArray(),
            Enumerable.Range(0, 3).Select(_ => Enumerable.Repeat(1.0 / 3, 3).ToArray()).ToArray(),
            Enumerable.Range(0, 3).Select(_ => Enumerable.Repeat(1.0 / 6, 6).ToArray()).ToArray(),
            Enumerable.Range(0, 3).Select(_ => Enumerable.Repeat(1.0 / 5, 5).ToArray()).ToArray(), [[0], [0], [0]], [[1], [1], [1]]);
        var fittedScore = HmmBaumWelch.Score(model, standardizedHeldOut) / 2000;
        var untrainedScore = HmmBaumWelch.Score(untrained.Model(), standardizedHeldOut) / 2000;
        var noMemoryScore = HmmBaumWelch.Score(memoryless.Model(), standardizedHeldOut) / 2000;
        // Independent probability-domain scaled oracle validates all held-out totals too.
        Near(standardizedHeldOut.Sum(segment => IndependentOracle.Scaled(fitted, segment).LogLikelihood) / 2000, fittedScore);
        Near(standardizedHeldOut.Sum(segment => IndependentOracle.Scaled(untrained, segment).LogLikelihood) / 2000, untrainedScore);
        Near(standardizedHeldOut.Sum(segment => IndependentOracle.Scaled(memoryless, segment).LogLikelihood) / 2000, noMemoryScore);
        var report = new
        {
            ResearchOnly = true, Fixture = "SyntheticLearning/v1", TrainingHash = trainingHash, HeldOutHash = heldOutHash,
            TrainingObservations = 4000, HeldOutObservations = 2000,
            SelectedSeed = result.Selected!.Seed, Runtime = Environment.Version.ToString(), result.Options,
            result.Standardizer, Attempts = result.Attempts,
            Parameters = fitted, HeldOutNatsPerEvent = fittedScore, UntrainedNatsPerEvent = untrainedScore,
            NoMemoryNatsPerEvent = noMemoryScore, ImprovementOverUntrained = fittedScore - untrainedScore,
            ImprovementOverNoMemory = fittedScore - noMemoryScore, RequiredMargin = 1e-6
        };
        File.WriteAllText(Path.Combine(evidence, "synthetic-learning-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"selected={result.Selected.Seed} fitted={fittedScore:R} untrained={untrainedScore:R} no-memory={noMemoryScore:R}");
        output.WriteLine($"improvements={fittedScore - untrainedScore:R}, {fittedScore - noMemoryScore:R} nats/event");
        Assert.True(fittedScore - untrainedScore > 1e-6);
        Assert.True(fittedScore - noMemoryScore > 1e-6);
        foreach (var attempt in result.Attempts.Where(attempt => attempt.Status == HmmTrainingStatus.Converged))
        {
            Assert.Equal(3, attempt.InitialObservationIndices.Distinct().Count());
            foreach (var index in attempt.InitialObservationIndices) Assert.InRange(index, 0, 3999);
            for (var t = 1; t < attempt.Trace.Count; t++)
                Assert.True((attempt.Trace[t].Objective - attempt.Trace[t - 1].Objective) / Math.Max(1, Math.Abs(attempt.Trace[t - 1].Objective)) >= -1e-8);
            Assert.True(result.Selected.Trace[^1].Objective / 4000 >= attempt.Trace[^1].Objective / 4000 - 1e-10);
        }
    }

    internal static Definition DefinitionOf(HmmParameters model)
    {
        var k = model.StateCount; var d = model.ContinuousDimension;
        return new(Enumerable.Range(0, k).Select(model.Initial).ToArray(),
            Enumerable.Range(0, k).Select(i => Enumerable.Range(0, k).Select(j => model.Transition(i, j)).ToArray()).ToArray(),
            Enumerable.Range(0, k).Select(i => Enumerable.Range(0, 6).Select(e => model.Event(i, e)).ToArray()).ToArray(),
            model.HasContext ? Enumerable.Range(0, k).Select(i => Enumerable.Range(0, 5).Select(c => model.Context(i, c)).ToArray()).ToArray() : null,
            Enumerable.Range(0, k).Select(i => Enumerable.Range(0, d).Select(j => model.Mean(i, j)).ToArray()).ToArray(),
            Enumerable.Range(0, k).Select(i => Enumerable.Range(0, d).Select(j => model.Variance(i, j)).ToArray()).ToArray());
    }

    static string EvidenceDirectory([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var root = new DirectoryInfo(Path.GetDirectoryName(source)!);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Documents", "system", "Futures-ITI-Signal-HMM-Design-v0.1.md"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Could not find the research workspace for isolated evidence.");
        return Directory.CreateDirectory(Path.Combine(root.FullName, ".test-results", "hmm-c1")).FullName;
    }
}
