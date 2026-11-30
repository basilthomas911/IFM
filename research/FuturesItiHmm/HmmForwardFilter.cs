namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed record HmmForwardStep(
    long ObservationCount,
    IReadOnlyList<double> Prior,
    IReadOnlyList<double> LogEmission,
    IReadOnlyList<double> LogAlpha,
    IReadOnlyList<double> Alpha,
    double LogEvidence,
    double SequenceLogLikelihood,
    IReadOnlyList<double> NextEventProbabilities);

/// <summary>Single-threaded local research filter. Failed observations never partially advance its state.</summary>
public sealed class HmmForwardFilter
{
    readonly HmmParameters model;
    double[]? logAlpha;
    public long ObservationCount { get; private set; }
    public double SequenceLogLikelihood { get; private set; }

    public HmmForwardFilter(HmmParameters model)
    {
        ArgumentNullException.ThrowIfNull(model);
        this.model = model;
    }

    public void Reset()
    {
        logAlpha = null;
        ObservationCount = 0;
        SequenceLogLikelihood = 0;
    }

    public HmmForwardStep Observe(HmmObservation observation)
    {
        var emission = HmmEmission.LogLikelihoods(model, observation);
        var logPrior = new double[model.StateCount];
        var terms = new double[model.StateCount];
        for (var j = 0; j < model.StateCount; j++)
        {
            if (logAlpha is null) logPrior[j] = Math.Log(model.Initial(j));
            else
            {
                for (var i = 0; i < model.StateCount; i++)
                    terms[i] = logAlpha[i] + Math.Log(model.Transition(i, j));
                logPrior[j] = LogSumExp(terms);
            }
        }
        var nextLogAlpha = new double[model.StateCount];
        for (var j = 0; j < model.StateCount; j++) nextLogAlpha[j] = logPrior[j] + emission[j];
        var maximum = nextLogAlpha.Max();
        if (!double.IsFinite(maximum)) throw new HmmNumericalException("Observation has no finite normalizing likelihood.");
        // Normalize centered terms directly. Subtracting a large logEvidence from large
        // uncentered numerators loses precision and can break posterior normalization.
        for (var j = 0; j < model.StateCount; j++) nextLogAlpha[j] -= maximum;
        var centeredNormalizer = LogSumExp(nextLogAlpha);
        var logEvidence = maximum + centeredNormalizer;
        if (!double.IsFinite(logEvidence)) throw new HmmNumericalException("Observation evidence exceeded numerical range.");
        var total = SequenceLogLikelihood + logEvidence;
        if (!double.IsFinite(total)) throw new HmmNumericalException("Sequence log likelihood exceeded numerical range.");
        var prior = new double[model.StateCount];
        var alpha = new double[model.StateCount];
        for (var j = 0; j < model.StateCount; j++)
        {
            prior[j] = Math.Exp(logPrior[j]);
            nextLogAlpha[j] -= centeredNormalizer;
            alpha[j] = Math.Exp(nextLogAlpha[j]);
        }
        var nextEvent = new double[HmmParameters.EventCount];
        for (var j = 0; j < model.StateCount; j++)
        {
            for (var i = 0; i < model.StateCount; i++)
                terms[i] = nextLogAlpha[i] + Math.Log(model.Transition(i, j));
            var probability = Math.Exp(LogSumExp(terms));
            for (var e = 0; e < nextEvent.Length; e++) nextEvent[e] += probability * model.Event(j, e);
        }
        EnsureDistribution(alpha);
        EnsureDistribution(prior);
        EnsureDistribution(nextEvent);
        var count = checked(ObservationCount + 1);
        var result = new HmmForwardStep(count, Array.AsReadOnly(prior), emission,
            Array.AsReadOnly((double[])nextLogAlpha.Clone()), Array.AsReadOnly(alpha), logEvidence,
            total, Array.AsReadOnly(nextEvent));
        // Commit only after all computations and validation succeed.
        logAlpha = nextLogAlpha;
        ObservationCount = count;
        SequenceLogLikelihood = total;
        return result;
    }

    static double LogSumExp(double[] values)
    {
        var maximum = values.Max();
        if (double.IsNaN(maximum) || double.IsPositiveInfinity(maximum))
            throw new HmmNumericalException("Invalid log-space value.");
        if (double.IsNegativeInfinity(maximum)) return maximum;
        var sum = 0.0;
        foreach (var value in values) sum += Math.Exp(value - maximum);
        return maximum + Math.Log(sum);
    }

    static void EnsureDistribution(double[] values)
    {
        if (values.Any(value => !double.IsFinite(value) || value < 0 || value > 1 + HmmParameters.ProbabilityTolerance)
            || Math.Abs(values.Sum() - 1) > HmmParameters.ProbabilityTolerance)
            throw new HmmNumericalException("Calculated probabilities are not a normalized distribution.");
    }
}
