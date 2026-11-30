namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

// Test-only raw definitions and arithmetic. The oracle never calls production emission/filter helpers.
internal sealed record Definition(double[] Pi, double[][] A, double[][] E,
    double[][]? Q = null, double[][]? Means = null, double[][]? Variances = null)
{
    public HmmParameters Model() => new(Pi, A, E, Q, Means, Variances);

    public static Definition Categorical() => new([0.6, 0.4], [[0.8, 0.2], [0.3, 0.7]],
        [[0.5, 0.1, 0.1, 0.1, 0.1, 0.1], [0.1, 0.3, 0.2, 0.15, 0.15, 0.1]]);

    public static Definition Mixed() => new([0.5, 0.3, 0.2],
        [[0.8, 0.15, 0.05], [0.15, 0.75, 0.10], [0.10, 0.20, 0.70]],
        [[0.4, 0.025, 0.025, 0.025, 0.025, 0.5],
         [0.2, 0.1625, 0.1625, 0.1625, 0.1625, 0.15],
         [0.1, 0.2, 0.2, 0.2, 0.2, 0.1]],
        [[0.5, 0.125, 0.125, 0.125, 0.125], [0.3, 0.175, 0.175, 0.175, 0.175], [0.2, 0.2, 0.2, 0.2, 0.2]],
        [[0], [1], [-1]], [[1], [1], [1]]);
}

internal static class IndependentOracle
{
    public sealed record PosteriorResult(double Likelihood, double[][] Gamma, double[][][] Xi);

    public static PosteriorResult SmoothByEnumeratingCompletePaths(Definition model, IReadOnlyList<HmmObservation> observations)
    {
        var k = model.Pi.Length; var n = observations.Count;
        var gamma = Enumerable.Range(0, n).Select(_ => new double[k]).ToArray();
        var xi = Enumerable.Range(0, n - 1).Select(_ => Enumerable.Range(0, k).Select(_ => new double[k]).ToArray()).ToArray();
        var path = new int[n]; var likelihood = 0.0;
        Visit(0, 1);
        for (var t = 0; t < n; t++)
            for (var i = 0; i < k; i++)
            {
                gamma[t][i] /= likelihood;
                if (t < n - 1) for (var j = 0; j < k; j++) xi[t][i][j] /= likelihood;
            }
        return new(likelihood, gamma, xi);

        void Visit(int time, double mass)
        {
            if (time == n)
            {
                likelihood += mass;
                for (var t = 0; t < n; t++)
                {
                    gamma[t][path[t]] += mass;
                    if (t < n - 1) xi[t][path[t]][path[t + 1]] += mass;
                }
                return;
            }
            for (var state = 0; state < k; state++)
            {
                path[time] = state;
                Visit(time + 1, mass * (time == 0 ? model.Pi[state] : model.A[path[time - 1]][state]) * Density(model, observations[time], state));
            }
        }
    }

    public static double Density(Definition model, HmmObservation observation, int state)
    {
        var value = model.E[state][observation.EventSymbol];
        if (model.Q is not null) value *= model.Q[state][observation.ContextSymbol!.Value];
        for (var d = 0; d < observation.Continuous.Count; d++)
        {
            if (!observation.Observed[d]) continue;
            var difference = observation.Continuous[d] - model.Means![state][d];
            var variance = model.Variances![state][d];
            value *= Math.Exp(-difference * difference / (2 * variance)) / Math.Sqrt(2 * Math.PI * variance);
        }
        return value;
    }

    public sealed record Result(double Likelihood, double[] Alpha, double[] NextEvent);

    // Exhaust all K^T complete prefix paths; no forward recursion and no log-sum-exp.
    public static Result EnumeratePaths(Definition model, IReadOnlyList<HmmObservation> prefix)
    {
        var totals = new double[model.Pi.Length];
        Visit(0, -1, 1);
        var likelihood = totals.Sum();
        var alpha = totals.Select(value => value / likelihood).ToArray();
        var next = new double[6];
        // Extend each prefix mass by one hidden transition and event emission independently.
        for (var i = 0; i < totals.Length; i++)
            for (var j = 0; j < totals.Length; j++)
                for (var e = 0; e < 6; e++)
                    next[e] += totals[i] * model.A[i][j] * model.E[j][e] / likelihood;
        return new(likelihood, alpha, next);

        void Visit(int time, int previous, double mass)
        {
            if (time == prefix.Count) { totals[previous] += mass; return; }
            for (var state = 0; state < model.Pi.Length; state++)
            {
                var transition = time == 0 ? model.Pi[state] : model.A[previous][state];
                Visit(time + 1, state, mass * transition * Density(model, prefix[time], state));
            }
        }
    }

    // Separately written probability-domain scaled reference for sequences too long to enumerate.
    public static (double LogLikelihood, double[] Alpha) Scaled(Definition model, IReadOnlyList<HmmObservation> observations)
    {
        var alpha = new double[model.Pi.Length];
        var logLikelihood = 0.0;
        for (var t = 0; t < observations.Count; t++)
        {
            var next = new double[alpha.Length];
            for (var state = 0; state < alpha.Length; state++)
            {
                var prior = t == 0 ? model.Pi[state] : Enumerable.Range(0, alpha.Length).Sum(i => alpha[i] * model.A[i][state]);
                next[state] = prior * Density(model, observations[t], state);
            }
            var c = next.Sum();
            logLikelihood += Math.Log(c);
            alpha = next.Select(value => value / c).ToArray();
        }
        return (logLikelihood, alpha);
    }
}
