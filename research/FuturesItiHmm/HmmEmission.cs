namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed class HmmNumericalException(string message) : ArithmeticException(message)
{
    public string Code => "ModelNumericalFailure";
}

public static class HmmEmission
{
    public static double LogGaussian(double value, double mean, double variance)
    {
        if (!double.IsFinite(value) || !double.IsFinite(mean) || !double.IsFinite(variance) || variance <= 0)
            throw new ArgumentException("Gaussian inputs must be finite with strictly positive variance.");
        // Standardize before squaring; (value-mean)^2 can overflow even when the answer is representable.
        var residual = (value - mean) / Math.Sqrt(variance);
        var result = -0.5 * (Math.Log(2 * Math.PI) + Math.Log(variance) + residual * residual);
        if (!double.IsFinite(result)) throw new HmmNumericalException("Gaussian log density exceeded numerical range.");
        return result;
    }

    public static IReadOnlyList<double> LogLikelihoods(HmmParameters model, HmmObservation observation)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.Continuous.Count != model.ContinuousDimension)
            throw new ArgumentException("Observation dimension does not match the model.", nameof(observation));
        if (model.HasContext != observation.ContextSymbol.HasValue)
            throw new ArgumentException("Supply context (including explicit Unknown=4) exactly when context emissions are enabled.", nameof(observation));
        var result = new double[model.StateCount];
        for (var j = 0; j < model.StateCount; j++)
        {
            var log = Math.Log(model.Event(j, observation.EventSymbol));
            if (model.HasContext) log += Math.Log(model.Context(j, observation.ContextSymbol!.Value));
            for (var d = 0; d < model.ContinuousDimension; d++)
                if (observation.Observed[d])
                    log += LogGaussian(observation.Continuous[d], model.Mean(j, d), model.Variance(j, d));
            if (double.IsNaN(log) || double.IsPositiveInfinity(log))
                throw new HmmNumericalException("Invalid mixed-emission log likelihood.");
            result[j] = log;
        }
        return Array.AsReadOnly(result);
    }
}
