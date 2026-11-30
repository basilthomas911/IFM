namespace TomasAI.IFM.Research.FuturesItiHmm;

/// <summary>Immutable, already-transformed research HMM parameters; no production dependencies.</summary>
public sealed class HmmParameters
{
    public const int EventCount = 6;
    public const int ContextCount = 5;
    public const double ProbabilityTolerance = 1e-12;

    readonly double[] initial;
    readonly double[][] transitions;
    readonly double[][] events;
    readonly double[][]? contexts;
    readonly double[][] means;
    readonly double[][] variances;

    public int StateCount => initial.Length;
    public int ContinuousDimension { get; }
    public bool HasContext => contexts is not null;

    public HmmParameters(double[] initial, double[][] transitions, double[][] events,
        double[][]? contexts = null, double[][]? means = null, double[][]? variances = null)
    {
        ArgumentNullException.ThrowIfNull(initial);
        if (initial.Length == 0) throw new ArgumentException("At least one hidden state is required.", nameof(initial));
        this.initial = (double[])initial.Clone();
        ValidateProbabilities(this.initial, nameof(initial));
        this.transitions = CopyMatrix(transitions, StateCount, StateCount, nameof(transitions), true);
        this.events = CopyMatrix(events, StateCount, EventCount, nameof(events), true);
        this.contexts = contexts is null ? null : CopyMatrix(contexts, StateCount, ContextCount, nameof(contexts), true);
        if ((means is null) != (variances is null))
            throw new ArgumentException("Means and variances must be supplied together.");
        if (means is null)
        {
            this.means = Enumerable.Range(0, StateCount).Select(_ => Array.Empty<double>()).ToArray();
            this.variances = Enumerable.Range(0, StateCount).Select(_ => Array.Empty<double>()).ToArray();
            return;
        }
        if (means.Length != StateCount || means[0] is null)
            throw new ArgumentException("Means must have one row per hidden state.", nameof(means));
        ContinuousDimension = means[0].Length;
        this.means = CopyMatrix(means, StateCount, ContinuousDimension, nameof(means), false);
        this.variances = CopyMatrix(variances!, StateCount, ContinuousDimension, nameof(variances), false);
        if (this.variances.Any(row => row.Any(value => value <= 0)))
            throw new ArgumentException("Every Gaussian variance must be strictly positive.", nameof(variances));
    }

    public double Initial(int state) => initial[state];
    public double Transition(int from, int to) => transitions[from][to];
    public double Event(int state, int symbol) => events[state][symbol];
    public double Context(int state, int symbol) => contexts is null
        ? throw new InvalidOperationException("Context emissions are disabled for this model.")
        : contexts[state][symbol];
    public double Mean(int state, int dimension) => means[state][dimension];
    public double Variance(int state, int dimension) => variances[state][dimension];

    static double[][] CopyMatrix(double[][] matrix, int rows, int columns, string name, bool probabilities)
    {
        ArgumentNullException.ThrowIfNull(matrix, name);
        if (matrix.Length != rows) throw new ArgumentException($"Expected {rows} rows.", name);
        var copy = new double[rows][];
        for (var i = 0; i < rows; i++)
        {
            if (matrix[i] is null || matrix[i].Length != columns)
                throw new ArgumentException($"Row {i} must contain {columns} values.", name);
            copy[i] = (double[])matrix[i].Clone();
            if (copy[i].Any(value => !double.IsFinite(value)))
                throw new ArgumentException("Parameters must be finite.", name);
            if (probabilities) ValidateProbabilities(copy[i], name);
        }
        return copy;
    }

    static void ValidateProbabilities(double[] row, string name)
    {
        if (row.Any(value => !double.IsFinite(value) || value < 0 || value > 1)
            || Math.Abs(row.Sum() - 1) > ProbabilityTolerance)
            throw new ArgumentException("Probability rows must be finite, nonnegative, and sum to one within 1e-12.", name);
        // Only remove accepted floating-point roundoff, never repair an invalid distribution.
        var sum = row.Sum();
        for (var i = 0; i < row.Length; i++) row[i] /= sum;
    }
}
