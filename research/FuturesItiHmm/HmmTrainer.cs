namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed record HmmTrainingOptions(int MaximumIterations = 200, int StableIterations = 5,
    double RelativeTolerance = 1e-6, double MaximumObjectiveDecrease = 1e-8);
public enum HmmTrainingStatus { Converged, MaximumIterations, NumericalFailure, ObjectiveDecreased, InsufficientSeedRows }
public sealed record HmmTrainingIteration(int Iteration, double LogLikelihood, double Objective, double RelativeChange,
    double MaximumParameterDelta, IReadOnlyList<double> Occupancy, int VarianceFloorHits,
    IReadOnlyList<HmmUnobservedDimension> UnobservedDimensions);
public sealed record HmmTrainingAttempt(ulong Seed, HmmTrainingStatus Status, HmmParameters? Model,
    IReadOnlyList<int> InitialObservationIndices, IReadOnlyList<HmmTrainingIteration> Trace, string? Error)
{
    public string RandomAlgorithm => Seed == 0 ? "ProvidedParameters" : "xorshift64star-u52-dirichlet-exp-v1";
}
public sealed record HmmFitResult(HmmStandardizer Standardizer, long ObservationCount,
    IReadOnlyList<HmmTrainingAttempt> Attempts, HmmTrainingAttempt? Selected, HmmTrainingOptions Options)
{
    public string Status => Selected is null ? "ModelFitFailed" : "Converged";
    public HmmParameters? Model => Selected?.Model;
}

/// <summary>Offline research MAP/EM fitting. This API receives training data only, never held-out observations or hidden truth.</summary>
public static class HmmTrainer
{
    public static HmmFitResult Fit(IReadOnlyList<IReadOnlyList<HmmObservation>> rawTraining,
        int stateCount = 3, HmmTrainingOptions? options = null, IReadOnlyList<ulong>? seeds = null)
    {
        options ??= new(); Validate(options);
        if (stateCount <= 0) throw new ArgumentOutOfRangeException(nameof(stateCount));
        var data = HmmStandardizer.Snapshot(rawTraining);
        var standardizer = HmmStandardizer.Fit(data);
        var standardized = standardizer.Transform(data);
        var flat = standardized.SelectMany(segment => segment).ToArray();
        var complete = Enumerable.Range(0, flat.Length).Where(i => flat[i].Observed.All(v => v)).ToArray();
        var chosenSeeds = seeds?.ToArray() ?? [11UL, 29UL, 47UL];
        if (chosenSeeds.Length == 0 || chosenSeeds.Any(seed => seed == 0) || chosenSeeds.Distinct().Count() != chosenSeeds.Length)
            throw new ArgumentException("Supply distinct nonzero trainer seeds.", nameof(seeds));
        var attempts = new List<HmmTrainingAttempt>();
        foreach (var seed in chosenSeeds)
        {
            if (complete.Length < stateCount)
            {
                attempts.Add(new(seed, HmmTrainingStatus.InsufficientSeedRows, null, Array.Empty<int>(),
                    Array.Empty<HmmTrainingIteration>(), "Fewer than K distinct complete observations for initialization."));
                continue;
            }
            var (model, indices) = Initialize(flat, complete, stateCount, seed);
            attempts.Add(Train(model, standardized, options, seed, indices));
        }
        HmmTrainingAttempt? selected = null;
        foreach (var attempt in attempts.Where(attempt => attempt.Status == HmmTrainingStatus.Converged))
        {
            if (selected is null) { selected = attempt; continue; }
            var difference = attempt.Trace[^1].Objective / flat.Length - selected.Trace[^1].Objective / flat.Length;
            if (difference > 1e-10 || Math.Abs(difference) <= 1e-10 && attempt.Seed < selected.Seed) selected = attempt;
        }
        return new(standardizer, flat.Length, attempts.AsReadOnly(), selected, options);
    }

    /// <summary>Controlled fixtures/warm starts in already-standardized units; no hidden transform or held-out selection.</summary>
    public static HmmTrainingAttempt FitInitialized(HmmParameters initial,
        IReadOnlyList<IReadOnlyList<HmmObservation>> standardizedTraining, HmmTrainingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(initial);
        options ??= new(); Validate(options);
        return Train(initial, HmmStandardizer.Snapshot(standardizedTraining), options, 0, Array.Empty<int>());
    }

    static HmmTrainingAttempt Train(HmmParameters initial, IReadOnlyList<IReadOnlyList<HmmObservation>> data,
        HmmTrainingOptions options, ulong seed, IReadOnlyList<int> indices)
    {
        var trace = new List<HmmTrainingIteration>();
        try
        {
            var current = initial;
            var counts = HmmBaumWelch.Expectation(current, data);
            var objective = HmmBaumWelch.Objective(current, counts.LogLikelihood);
            if (!double.IsFinite(objective)) throw new HmmNumericalException("Initial MAP objective must be finite (A/E/Q strictly positive).");
            trace.Add(Diagnostic(0, current, counts, objective, 0, 0));
            var stable = 0;
            for (var iteration = 1; iteration <= options.MaximumIterations; iteration++)
            {
                var update = HmmBaumWelch.Maximize(current, counts);
                var next = update.Model;
                var nextCounts = HmmBaumWelch.Expectation(next, data);
                var nextObjective = HmmBaumWelch.Objective(next, nextCounts.LogLikelihood);
                if (!double.IsFinite(nextObjective)) throw new HmmNumericalException("MAP objective must remain finite.");
                var signedChange = (nextObjective - objective) / Math.Max(1, Math.Abs(objective));
                trace.Add(Diagnostic(iteration, next, nextCounts, nextObjective, Math.Abs(signedChange), Delta(current, next), update));
                if (signedChange < -options.MaximumObjectiveDecrease)
                    return Attempt(HmmTrainingStatus.ObjectiveDecreased, null, "Penalized objective decreased beyond tolerance.");
                stable = Math.Abs(signedChange) <= options.RelativeTolerance ? stable + 1 : 0;
                current = next; counts = nextCounts; objective = nextObjective;
                if (stable >= options.StableIterations) return Attempt(HmmTrainingStatus.Converged, current, null);
            }
            return Attempt(HmmTrainingStatus.MaximumIterations, null, "Maximum iterations reached without the required stable sequence.");
        }
        catch (ArithmeticException error)
        {
            return Attempt(HmmTrainingStatus.NumericalFailure, null, error.Message);
        }

        HmmTrainingAttempt Attempt(HmmTrainingStatus status, HmmParameters? model, string? error)
            => new(seed, status, model, Array.AsReadOnly(indices.ToArray()), trace.AsReadOnly(), error);
    }

    static HmmTrainingIteration Diagnostic(int iteration, HmmParameters model, HmmExpectedCounts counts,
        double objective, double relative, double delta, HmmMaximizationResult? update = null)
        => new(iteration, counts.LogLikelihood, objective, relative, delta,
            Array.AsReadOnly(Enumerable.Range(0, model.StateCount).Select(counts.Occupancy).ToArray()),
            update?.VarianceFloorHits ?? Enumerable.Range(0, model.StateCount).Sum(i => Enumerable.Range(0, model.ContinuousDimension).Count(d => model.Variance(i, d) <= HmmBaumWelch.VarianceFloor)),
            update?.UnobservedDimensions ?? Array.Empty<HmmUnobservedDimension>());

    static (HmmParameters Model, IReadOnlyList<int> Indices) Initialize(HmmObservation[] flat, int[] complete, int k, ulong seed)
    {
        var random = new TrainingRandom(seed); var dimension = flat[0].Continuous.Count;
        var e = Enumerable.Range(0, k).Select(_ => random.Dirichlet(6)).ToArray();
        var q = flat[0].ContextSymbol.HasValue ? Enumerable.Range(0, k).Select(_ => random.Dirichlet(5)).ToArray() : null;
        var candidates = (int[])complete.Clone(); var indices = new int[k];
        for (var i = 0; i < k; i++)
        {
            var pick = i + (int)(random.Uniform() * (candidates.Length - i));
            (candidates[i], candidates[pick]) = (candidates[pick], candidates[i]); indices[i] = candidates[i];
        }
        var means = indices.Select(i => flat[i].Continuous.ToArray()).ToArray();
        var variance = Enumerable.Range(0, k).Select(_ => Enumerable.Repeat(1.0, dimension).ToArray()).ToArray();
        var pi = Enumerable.Repeat(1.0 / k, k).ToArray();
        var a = Enumerable.Range(0, k).Select(_ => Enumerable.Repeat(1.0 / k, k).ToArray()).ToArray();
        return (new(pi, a, e, q, means, variance), Array.AsReadOnly(indices));
    }

    static double Delta(HmmParameters a, HmmParameters b)
    {
        var maximum = 0.0;
        void Include(double x, double y) => maximum = Math.Max(maximum, Math.Abs(x - y));
        for (var i = 0; i < a.StateCount; i++)
        {
            Include(a.Initial(i), b.Initial(i));
            for (var j = 0; j < a.StateCount; j++) Include(a.Transition(i, j), b.Transition(i, j));
            for (var e = 0; e < 6; e++) Include(a.Event(i, e), b.Event(i, e));
            if (a.HasContext) for (var c = 0; c < 5; c++) Include(a.Context(i, c), b.Context(i, c));
            for (var d = 0; d < a.ContinuousDimension; d++) { Include(a.Mean(i, d), b.Mean(i, d)); Include(a.Variance(i, d), b.Variance(i, d)); }
        }
        if (!double.IsFinite(maximum)) throw new HmmNumericalException("Parameter delta exceeded numerical range.");
        return maximum;
    }

    static void Validate(HmmTrainingOptions options)
    {
        if (options.MaximumIterations <= 0 || options.StableIterations <= 0
            || !double.IsFinite(options.RelativeTolerance) || options.RelativeTolerance < 0
            || !double.IsFinite(options.MaximumObjectiveDecrease) || options.MaximumObjectiveDecrease < 0)
            throw new ArgumentException("Training options must be finite and nonnegative with positive iteration limits.", nameof(options));
    }

    sealed class TrainingRandom(ulong seed)
    {
        ulong state = seed;
        public double Uniform()
        {
            state ^= state >> 12; state ^= state << 25; state ^= state >> 27;
            return ((unchecked(state * 2685821657736338717UL) >> 12) + 0.5) / 4503599627370496.0;
        }
        public double[] Dirichlet(int size)
        {
            var values = Enumerable.Range(0, size).Select(_ => -Math.Log(Uniform())).ToArray();
            var total = values.Sum();
            return values.Select(value => value / total).ToArray();
        }
    }
}
