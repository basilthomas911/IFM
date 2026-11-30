namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed record HeadRow(string Wave, string Session, bool DcAnchor, int Label, double[] Features);
public sealed record HeadFit(double Intercept, double[] Coefficients, double Lambda, int Iterations,
    double Loss, double GradientInfinity, bool Converged);
public sealed record HeadEvaluation(double Loss, double[] Gradient);

public static class OutcomeMath
{
    public static double Sigmoid(double z) => z >= 0 ? 1 / (1 + Math.Exp(-z)) : Math.Exp(z) / (1 + Math.Exp(z));
    // Log(1+x) uses the compensated identity to retain tiny positive x on .NET 10.
    public static double Log1P(double x) { var y = 1 + x; return y == 1 ? x : Math.Log(y) * x / (y - 1); }
    public static double Softplus(double x) => Math.Max(x, 0) + Log1P(Math.Exp(-Math.Abs(x)));
    public static double Loss(double z, int y)
    {
        if (!double.IsFinite(z) || y is not (0 or 1)) throw new ArgumentException("Finite logit and binary outcome required.");
        return Softplus(y == 1 ? -z : z);
    }
}

/// <summary>Research logistic MAP fit using deterministic L-BFGS/Armijo search, episode-balanced snapshots.</summary>
public static class OutcomeHead
{
    public static double[] WaveWeights(IReadOnlyList<HeadRow> rows)
    {
        var counts = rows.GroupBy(r => r.Wave).ToDictionary(g => g.Key, g => g.Count());
        return rows.Select(r => 1.0 / counts[r.Wave]).ToArray();
    }
    public static double Logit(HeadFit fit, IReadOnlyList<double> features)
    {
        if (features.Count != fit.Coefficients.Length || features.Any(x => !double.IsFinite(x))) throw new ArgumentException("Head schema mismatch.");
        var z = fit.Intercept;
        for (int i = 0; i < features.Count; i++) z += features[i] * fit.Coefficients[i];
        if (!double.IsFinite(z)) throw new HmmNumericalException("Nonfinite outcome logit.");
        return z;
    }
    public static HeadEvaluation Evaluate(IReadOnlyList<HeadRow> rows, double[] theta, double lambda)
    {
        if (rows.Count == 0 || theta.Length < 2 || !double.IsFinite(lambda) || lambda <= 0
            || theta.Any(x => !double.IsFinite(x)) || rows.Any(r => r.Features.Length != theta.Length - 1
                || r.Features.Any(x => !double.IsFinite(x)) || r.Label is not (0 or 1)))
            throw new ArgumentException("Valid head training data/parameters required.");
        if (rows.GroupBy(r => r.Wave).Any(g => g.Select(r => (r.Label, r.Session)).Distinct().Count() != 1))
            throw new ArgumentException("A wave must have a single outcome/session.");
        var weights = WaveWeights(rows); var mass = weights.Sum(); var gradient = new double[theta.Length]; double loss = 0;
        for (int n = 0; n < rows.Count; n++)
        {
            var r = rows[n]; double z = theta[0]; for (int d = 0; d < r.Features.Length; d++) z += theta[d + 1] * r.Features[d];
            loss += weights[n] / mass * OutcomeMath.Loss(z, r.Label);
            var residual = r.Label == 1 ? -OutcomeMath.Sigmoid(-z) : OutcomeMath.Sigmoid(z);
            gradient[0] += weights[n] / mass * residual;
            for (int d = 0; d < r.Features.Length; d++) gradient[d + 1] += weights[n] / mass * residual * r.Features[d];
        }
        for (int d = 1; d < theta.Length; d++) { loss += lambda / 2 * theta[d] * theta[d]; gradient[d] += lambda * theta[d]; }
        if (!double.IsFinite(loss) || gradient.Any(x => !double.IsFinite(x))) throw new HmmNumericalException("Invalid head objective/gradient.");
        return new(loss, gradient);
    }
    public static HeadFit Fit(IReadOnlyList<HeadRow> rows, double lambda)
    {
        if (rows.Count == 0 || rows.Select(r => r.Label).Distinct().Count() != 2)
            throw new ArgumentException("Both outcome classes required.");
        var theta = new double[rows[0].Features.Length + 1]; var value = Evaluate(rows, theta, lambda);
        var history = new List<(double[] S, double[] Y, double Rho)>();
        for (int iteration = 0; iteration <= 1000; iteration++)
        {
            var norm = value.Gradient.Max(Math.Abs);
            if (norm <= 1e-6 || iteration == 1000)
                return new(theta[0], theta.Skip(1).ToArray(), lambda, iteration, value.Loss, norm, norm <= 1e-6);
            var q = (double[])value.Gradient.Clone(); var alpha = new double[history.Count];
            for (int i = history.Count - 1; i >= 0; i--)
            { alpha[i] = history[i].Rho * Dot(history[i].S, q); Add(q, history[i].Y, -alpha[i]); }
            var scale = history.Count == 0 ? 1 : Dot(history[^1].S, history[^1].Y) / Dot(history[^1].Y, history[^1].Y);
            var direction = q.Select(v => v * scale).ToArray();
            for (int i = 0; i < history.Count; i++) Add(direction, history[i].S, alpha[i] - history[i].Rho * Dot(history[i].Y, direction));
            for (int i = 0; i < direction.Length; i++) direction[i] = -direction[i];
            var descent = Dot(direction, value.Gradient);
            if (!(descent < 0)) { history.Clear(); direction = value.Gradient.Select(x => -x).ToArray(); descent = -Dot(value.Gradient, value.Gradient); }
            var step = 1.0; double[]? next = null; HeadEvaluation? candidate = null;
            for (int search = 0; search < 60; search++, step *= .5)
            {
                var trial = theta.Zip(direction, (x, d) => x + step * d).ToArray();
                var evaluated = Evaluate(rows, trial, lambda);
                if (evaluated.Loss <= value.Loss + 1e-4 * step * descent) { next = trial; candidate = evaluated; break; }
            }
            if (next is null || candidate is null) return new(theta[0], theta.Skip(1).ToArray(), lambda, iteration, value.Loss, norm, false);
            var s = next.Zip(theta, (a, b) => a - b).ToArray(); var y = candidate.Gradient.Zip(value.Gradient, (a, b) => a - b).ToArray();
            var sy = Dot(s, y);
            if (sy > 1e-12) { history.Add((s, y, 1 / sy)); if (history.Count > 10) history.RemoveAt(0); }
            theta = next; value = candidate;
        }
        throw new InvalidOperationException("Unreachable optimizer state.");
    }
    static double Dot(double[] a, double[] b) { double result = 0; for (int i = 0; i < a.Length; i++) result += a[i] * b[i]; return result; }
    static void Add(double[] target, double[] x, double scale) { for (int i = 0; i < target.Length; i++) target[i] += scale * x[i]; }
}

public sealed record FeatureTransform(double[] Means, double[] Scales, int[] Columns)
{
    public static FeatureTransform Fit(IReadOnlyList<HeadRow> training, int[] columns)
    {
        if (training.Count == 0) throw new ArgumentException("Head training required.");
        var means = new double[columns.Length]; var scales = new double[columns.Length];
        for (int i = 0; i < columns.Length; i++)
        {
            var values = training.Select(r => r.Features[columns[i]]).ToArray();
            if (values.Any(x => !double.IsFinite(x))) throw new ArgumentException("Observed head features must be finite.");
            means[i] = values.Average(); scales[i] = Math.Max(1e-6, Math.Sqrt(values.Sum(x => (x - means[i]) * (x - means[i])) / values.Length));
        }
        return new(means, scales, (int[])columns.Clone());
    }
    public double[] Apply(double[] features)
    {
        if (Means.Length != Scales.Length || Means.Length != Columns.Length || features.Any(x => !double.IsFinite(x))
            || Scales.Any(x => !double.IsFinite(x) || x < 1e-6) || Means.Any(x => !double.IsFinite(x)))
            throw new ArgumentException("Invalid head transform.");
        var copy = (double[])features.Clone();
        for (int i = 0; i < Columns.Length; i++) copy[Columns[i]] = (copy[Columns[i]] - Means[i]) / Scales[i];
        return copy;
    }
}

public static class HeadSchema
{
    public static readonly string[] Names = ["alpha0","alpha1","eventDc","eventExtreme","eventReversal","eventExtended","eventOvershootReversal",
        "direction","stopDistance","targetDistance","tightened","excursion","timeRemaining","adx","adxChange","alignedDi","ema20_50","ema50_200",
        "contextBull","contextBear","contextRange","contextUnknown"];
    public static readonly int[] Continuous = [8,9,11,12,13,14,15,16,17];
    public static readonly int[] DirectContinuous = [6,7,9,10,11,12,13,14,15,20,21];
    public static double[] Compose(double[] alpha, int e, int c, int sign, double[] raw, double[] geometry)
    {
        if (alpha.Length != 3 || raw.Length != 7 || geometry.Length != 5 || e is < 0 or > 5 || c is < 0 or > 4
            || sign is not (-1 or 1) || alpha.Any(v => !double.IsFinite(v) || v < 0) || Math.Abs(alpha.Sum() - 1) > 1e-12
            || raw.Any(v => !double.IsFinite(v)) || geometry.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Complete canonical head inputs required.");
        return [alpha[0], alpha[1], e == 0 ? 1 : 0,e == 1 ? 1 : 0,e == 2 ? 1 : 0,e == 3 ? 1 : 0,e == 4 ? 1 : 0,
            sign,geometry[0],geometry[1],geometry[2],geometry[3],geometry[4],raw[1],raw[2],sign * raw[3],raw[4],raw[5],
            c == 0 ? 1 : 0,c == 1 ? 1 : 0,c == 2 ? 1 : 0,c == 4 ? 1 : 0];
    }
    public static double[] Direct(double[] full, double rawDi, double elapsed) => [.. full.Skip(2), rawDi, elapsed];
}
