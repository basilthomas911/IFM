namespace TomasAI.IFM.Research.FuturesItiHmm;

/// <summary>Training-only population transform. Missing values remain masked, not zero measurements.</summary>
public sealed class HmmStandardizer
{
    public const double ScaleFloor = 1e-6;
    public IReadOnlyList<double> Means { get; }
    public IReadOnlyList<double> Scales { get; }
    public IReadOnlyList<long> ObservedCounts { get; }
    public int Dimension => Means.Count;
    HmmStandardizer(double[] means, double[] scales, long[] counts)
    {
        Means = Array.AsReadOnly(means); Scales = Array.AsReadOnly(scales); ObservedCounts = Array.AsReadOnly(counts);
    }
    public static HmmStandardizer Fit(IReadOnlyList<IReadOnlyList<HmmObservation>> training)
    {
        var snapshot = Snapshot(training);
        var d = snapshot[0][0].Continuous.Count;
        var means = new double[d]; var m2 = new double[d]; var counts = new long[d];
        foreach (var observation in snapshot.SelectMany(segment => segment))
            for (var j = 0; j < d; j++)
            {
                if (!observation.Observed[j]) continue;
                counts[j]++;
                var delta = observation.Continuous[j] - means[j];
                means[j] += delta / counts[j];
                m2[j] += delta * (observation.Continuous[j] - means[j]);
            }
        var scales = new double[d];
        for (var j = 0; j < d; j++)
        {
            // No-data dimensions are explicitly diagnosed. Full-dimensional initialization cannot
            // fit them, but the transform can still preserve a wholly masked observation stream.
            scales[j] = counts[j] == 0 ? 1 : Math.Max(ScaleFloor, Math.Sqrt(Math.Max(0, m2[j] / counts[j])));
            if (!double.IsFinite(means[j]) || !double.IsFinite(scales[j]))
                throw new HmmNumericalException("Training transform exceeded numerical range.");
        }
        return new(means, scales, counts);
    }
    public HmmObservation Transform(HmmObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.Continuous.Count != Dimension) throw new ArgumentException("Transform dimension mismatch.", nameof(observation));
        var values = new double[Dimension];
        for (var d = 0; d < Dimension; d++)
        {
            values[d] = observation.Observed[d] ? (observation.Continuous[d] - Means[d]) / Scales[d] : double.NaN;
            if (observation.Observed[d] && !double.IsFinite(values[d])) throw new HmmNumericalException("Transformed observation exceeded numerical range.");
        }
        return new(observation.EventSymbol, observation.ContextSymbol, values, observation.Observed.ToArray());
    }
    public IReadOnlyList<IReadOnlyList<HmmObservation>> Transform(IReadOnlyList<IReadOnlyList<HmmObservation>> segments)
        => Array.AsReadOnly(Snapshot(segments).Select(segment => (IReadOnlyList<HmmObservation>)Array.AsReadOnly(segment.Select(Transform).ToArray())).ToArray());

    internal static IReadOnlyList<IReadOnlyList<HmmObservation>> Snapshot(IReadOnlyList<IReadOnlyList<HmmObservation>> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0) throw new ArgumentException("At least one training segment is required.", nameof(segments));
        var copy = new List<IReadOnlyList<HmmObservation>>(); int? dimension = null; bool? context = null;
        foreach (var segment in segments)
        {
            if (segment is null || segment.Count == 0) throw new ArgumentException("Training segments must be nonempty.", nameof(segments));
            var observations = segment.ToArray();
            foreach (var observation in observations)
            {
                ArgumentNullException.ThrowIfNull(observation);
                dimension ??= observation.Continuous.Count; context ??= observation.ContextSymbol.HasValue;
                if (dimension != observation.Continuous.Count || context != observation.ContextSymbol.HasValue)
                    throw new ArgumentException("All observations must share dimension and context schema.", nameof(segments));
            }
            copy.Add(Array.AsReadOnly(observations));
        }
        return copy.AsReadOnly();
    }
}
