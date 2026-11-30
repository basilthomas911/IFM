namespace TomasAI.IFM.Research.FuturesItiHmm;

/// <summary>Immutable public view of sufficient statistics computed only from supplied training segments.</summary>
public sealed class HmmExpectedCounts
{
    internal HmmParameters Source { get; }
    internal double[] Starts { get; }
    internal double[][] Transitions { get; }
    internal double[][] Events { get; }
    internal double[][] Contexts { get; }
    internal double[] Occupancies { get; }
    internal double[][] Weights { get; }
    internal double[][] Means { get; }
    internal double[][] M2 { get; }
    public int SegmentCount { get; internal set; }
    public long ObservationCount { get; internal set; }
    public double LogLikelihood { get; internal set; }
    internal HmmExpectedCounts(HmmParameters model)
    {
        Source = model; var k = model.StateCount; var d = model.ContinuousDimension;
        Starts = new double[k]; Occupancies = new double[k];
        Transitions = Matrix(k, k); Events = Matrix(k, 6); Contexts = Matrix(k, model.HasContext ? 5 : 0);
        Weights = Matrix(k, d); Means = Matrix(k, d); M2 = Matrix(k, d);
    }
    internal static double[][] Matrix(int rows, int columns) => Enumerable.Range(0, rows).Select(_ => new double[columns]).ToArray();
    public double InitialCount(int state) => Starts[state];
    public double TransitionCount(int from, int to) => Transitions[from][to];
    public double EventCount(int state, int symbol) => Events[state][symbol];
    public double ContextCount(int state, int symbol) => Contexts[state][symbol];
    public double Occupancy(int state) => Occupancies[state];
    public double ObservedWeight(int state, int dimension) => Weights[state][dimension];
    public double ObservedMean(int state, int dimension) => Means[state][dimension];
    public double CenteredSumSquares(int state, int dimension) => M2[state][dimension];
}

public sealed record HmmUnobservedDimension(int State, int Dimension);
public sealed record HmmMaximizationResult(HmmParameters Model,
    IReadOnlyList<HmmUnobservedDimension> UnobservedDimensions, int VarianceFloorHits);

public static class HmmBaumWelch
{
    public const double VarianceFloor = 1e-4;
    public const double Pseudocount = 1;

    public static HmmExpectedCounts Expectation(HmmParameters model, IReadOnlyList<IReadOnlyList<HmmObservation>> segments)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0) throw new ArgumentException("At least one nonempty training segment is required.", nameof(segments));
        var counts = new HmmExpectedCounts(model);
        foreach (var segment in segments)
        {
            var posterior = HmmSmoother.Infer(model, segment);
            counts.SegmentCount++;
            counts.ObservationCount += segment.Count;
            counts.LogLikelihood += posterior.LogLikelihood;
            if (!double.IsFinite(counts.LogLikelihood)) throw new HmmNumericalException("Training likelihood exceeded numerical range.");
            for (var i = 0; i < model.StateCount; i++) counts.Starts[i] += posterior.Posterior(0, i);
            for (var t = 0; t < segment.Count; t++)
            {
                var observation = segment[t];
                for (var i = 0; i < model.StateCount; i++)
                {
                    var weight = posterior.Posterior(t, i);
                    counts.Occupancies[i] += weight;
                    counts.Events[i][observation.EventSymbol] += weight;
                    if (model.HasContext) counts.Contexts[i][observation.ContextSymbol!.Value] += weight;
                    for (var d = 0; d < model.ContinuousDimension; d++)
                    {
                        if (!observation.Observed[d] || weight == 0) continue;
                        var total = counts.Weights[i][d] + weight;
                        var delta = observation.Continuous[d] - counts.Means[i][d];
                        var mean = counts.Means[i][d] + weight / total * delta;
                        counts.M2[i][d] += weight * delta * (observation.Continuous[d] - mean);
                        counts.Means[i][d] = mean;
                        counts.Weights[i][d] = total;
                    }
                    if (t < segment.Count - 1)
                        for (var j = 0; j < model.StateCount; j++)
                            counts.Transitions[i][j] += posterior.TransitionPosterior(t, i, j);
                }
            }
        }
        return counts;
    }

    public static HmmMaximizationResult Maximize(HmmParameters previous, HmmExpectedCounts counts)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(counts);
        if (!ReferenceEquals(previous, counts.Source)) throw new ArgumentException("Expected counts belong to a different model.", nameof(counts));
        var k = previous.StateCount; var dimension = previous.ContinuousDimension;
        var pi = counts.Starts.Select(value => value / counts.SegmentCount).ToArray();
        var a = HmmExpectedCounts.Matrix(k, k); var e = HmmExpectedCounts.Matrix(k, 6);
        var q = previous.HasContext ? HmmExpectedCounts.Matrix(k, 5) : null;
        var means = HmmExpectedCounts.Matrix(k, dimension); var variances = HmmExpectedCounts.Matrix(k, dimension);
        var unobserved = new List<HmmUnobservedDimension>(); var floorHits = 0;
        for (var i = 0; i < k; i++)
        {
            var transitions = counts.Transitions[i].Sum();
            for (var j = 0; j < k; j++) a[i][j] = (counts.Transitions[i][j] + Pseudocount) / (transitions + k * Pseudocount);
            for (var symbol = 0; symbol < 6; symbol++) e[i][symbol] = (counts.Events[i][symbol] + Pseudocount) / (counts.Occupancies[i] + 6 * Pseudocount);
            if (q is not null)
                for (var c = 0; c < 5; c++) q[i][c] = (counts.Contexts[i][c] + Pseudocount) / (counts.Occupancies[i] + 5 * Pseudocount);
            for (var d = 0; d < dimension; d++)
            {
                var weight = counts.Weights[i][d];
                if (weight == 0)
                {
                    means[i][d] = previous.Mean(i, d); variances[i][d] = previous.Variance(i, d);
                    unobserved.Add(new(i, d));
                    continue;
                }
                means[i][d] = counts.Means[i][d];
                var variance = counts.M2[i][d] / weight;
                if (!double.IsFinite(variance) || !double.IsFinite(means[i][d]))
                    throw new HmmNumericalException("Gaussian sufficient statistics exceeded numerical range.");
                if (variance < VarianceFloor) floorHits++;
                variances[i][d] = Math.Max(VarianceFloor, variance);
            }
        }
        return new(new(pi, a, e, q, means, variances), unobserved.AsReadOnly(), floorHits);
    }

    public static double Objective(HmmParameters model, double logLikelihood)
    {
        var result = logLikelihood;
        for (var i = 0; i < model.StateCount; i++)
        {
            for (var j = 0; j < model.StateCount; j++) result += Math.Log(model.Transition(i, j));
            for (var e = 0; e < 6; e++) result += Math.Log(model.Event(i, e));
            if (model.HasContext) for (var c = 0; c < 5; c++) result += Math.Log(model.Context(i, c));
        }
        return result;
    }

    public static double Score(HmmParameters model, IReadOnlyList<IReadOnlyList<HmmObservation>> segments)
    {
        ArgumentNullException.ThrowIfNull(model); ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0) throw new ArgumentException("Scoring requires nonempty segments.", nameof(segments));
        var sum = 0.0;
        foreach (var segment in segments)
        {
            if (segment is null || segment.Count == 0) throw new ArgumentException("Scoring segments must be nonempty.", nameof(segments));
            var filter = new HmmForwardFilter(model);
            foreach (var observation in segment) filter.Observe(observation);
            sum += filter.SequenceLogLikelihood;
        }
        if (!double.IsFinite(sum)) throw new HmmNumericalException("Scoring likelihood exceeded numerical range.");
        return sum;
    }
}
