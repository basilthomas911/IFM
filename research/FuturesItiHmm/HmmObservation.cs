namespace TomasAI.IFM.Research.FuturesItiHmm;

/// <summary>One accepted research event in training-standardized units. Missing is distinct from measured zero.</summary>
public sealed class HmmObservation
{
    public int EventSymbol { get; }
    public int? ContextSymbol { get; }
    public IReadOnlyList<double> Continuous { get; }
    public IReadOnlyList<bool> Observed { get; }

    public HmmObservation(int eventSymbol, int? contextSymbol = null,
        double[]? continuous = null, bool[]? observed = null)
    {
        if (eventSymbol is < 0 or >= HmmParameters.EventCount)
            throw new ArgumentOutOfRangeException(nameof(eventSymbol), "Unsupported predictor event symbol.");
        if (contextSymbol is < 0 or >= HmmParameters.ContextCount)
            throw new ArgumentOutOfRangeException(nameof(contextSymbol), "Unsupported context category; Unknown is category 4.");
        var values = continuous is null ? [] : (double[])continuous.Clone();
        var mask = observed is null ? Enumerable.Repeat(true, values.Length).ToArray() : (bool[])observed.Clone();
        if (mask.Length != values.Length)
            throw new ArgumentException("Observation values and mask must have identical dimensions.", nameof(observed));
        for (var i = 0; i < values.Length; i++)
            if (mask[i] && !double.IsFinite(values[i]))
                throw new ArgumentException("Observed values must be finite; explicitly mask unavailable measurements.", nameof(continuous));
        EventSymbol = eventSymbol;
        ContextSymbol = contextSymbol;
        Continuous = Array.AsReadOnly(values);
        Observed = Array.AsReadOnly(mask);
    }
}
