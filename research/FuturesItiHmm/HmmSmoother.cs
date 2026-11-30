namespace TomasAI.IFM.Research.FuturesItiHmm;

internal static class HmmLogMath
{
    internal static double Sum(double[] values)
    {
        var maximum = double.NegativeInfinity;
        foreach (var value in values)
        {
            if (double.IsNaN(value) || double.IsPositiveInfinity(value))
                throw new HmmNumericalException("Invalid training log-space value.");
            maximum = Math.Max(maximum, value);
        }
        if (double.IsNegativeInfinity(maximum)) return maximum;
        var sum = 0.0;
        foreach (var value in values) sum += Math.Exp(value - maximum);
        return maximum + Math.Log(sum);
    }

    internal static double[] Probabilities(double[] logs)
    {
        var maximum = logs.Max();
        if (!double.IsFinite(maximum)) throw new HmmNumericalException("Training posterior has no finite normalizer.");
        var shifted = logs.Select(value => value - maximum).ToArray();
        var normalizer = Sum(shifted);
        var result = shifted.Select(value => Math.Exp(value - normalizer)).ToArray();
        if (result.Any(value => !double.IsFinite(value)) || Math.Abs(result.Sum() - 1) > 1e-12)
            throw new HmmNumericalException("Training posterior is not normalized.");
        return result;
    }
}

/// <summary>Training-only smoothed state/transition posteriors; never use these as forecast features.</summary>
public sealed class HmmSmoothingResult
{
    readonly double[][] logBeta;
    readonly double[][] gamma;
    readonly double[][][] xi;
    public IReadOnlyList<HmmForwardStep> Forward { get; }
    public int ObservationCount => Forward.Count;
    public int StateCount => gamma[0].Length;
    public double LogLikelihood => Forward[^1].SequenceLogLikelihood;
    internal HmmSmoothingResult(HmmForwardStep[] forward, double[][] logBeta, double[][] gamma, double[][][] xi)
    {
        Forward = Array.AsReadOnly(forward);
        this.logBeta = logBeta; this.gamma = gamma; this.xi = xi;
    }
    public double LogBackward(int time, int state) => logBeta[time][state];
    public double Posterior(int time, int state) => gamma[time][state];
    public double TransitionPosterior(int time, int from, int to) => xi[time][from][to];
}

public static class HmmSmoother
{
    public static HmmSmoothingResult Infer(HmmParameters model, IReadOnlyList<HmmObservation> segment)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(segment);
        if (segment.Count == 0) throw new ArgumentException("Training segments must be nonempty.", nameof(segment));
        var filter = new HmmForwardFilter(model);
        var steps = segment.Select(filter.Observe).ToArray();
        var n = steps.Length; var k = model.StateCount;
        var beta = Enumerable.Range(0, n).Select(_ => new double[k]).ToArray();
        var terms = new double[k];
        for (var t = n - 2; t >= 0; t--)
            for (var i = 0; i < k; i++)
            {
                for (var j = 0; j < k; j++)
                    terms[j] = Math.Log(model.Transition(i, j)) + steps[t + 1].LogEmission[j] + beta[t + 1][j];
                beta[t][i] = HmmLogMath.Sum(terms) - steps[t + 1].LogEvidence;
                if (double.IsNaN(beta[t][i]) || double.IsPositiveInfinity(beta[t][i]))
                    throw new HmmNumericalException("Backward recursion exceeded numerical range.");
            }
        var gamma = new double[n][];
        var xi = new double[n - 1][][];
        for (var t = 0; t < n; t++)
        {
            for (var i = 0; i < k; i++) terms[i] = steps[t].LogAlpha[i] + beta[t][i];
            gamma[t] = HmmLogMath.Probabilities(terms);
            if (t == n - 1) continue;
            var pair = new double[k * k];
            for (var i = 0; i < k; i++)
                for (var j = 0; j < k; j++)
                    pair[i * k + j] = steps[t].LogAlpha[i] + Math.Log(model.Transition(i, j))
                        + steps[t + 1].LogEmission[j] + beta[t + 1][j];
            var probabilities = HmmLogMath.Probabilities(pair);
            xi[t] = Enumerable.Range(0, k).Select(i => probabilities.Skip(i * k).Take(k).ToArray()).ToArray();
        }
        return new(steps, beta, gamma, xi);
    }
}
