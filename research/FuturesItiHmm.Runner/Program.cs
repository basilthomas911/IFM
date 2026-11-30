using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using TomasAI.IFM.Research.FuturesItiHmm;

var json = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    RespectRequiredConstructorParameters = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    // A valid zero probability has log=-Infinity. Preserve it explicitly as a JSON string.
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
};
var training = args.Length == 2 && args[0] == "--train";
var smoothing = args.Length == 2 && args[0] == "--smooth";
if (args.Length != 1 && !training && !smoothing)
{
    Console.Error.WriteLine("Usage: dotnet run --project research/FuturesItiHmm.Runner -- <local-input.json>");
    Console.Error.WriteLine("   or: dotnet run --project research/FuturesItiHmm.Runner -- --train <local-training.json>");
    Console.Error.WriteLine("   or: dotnet run --project research/FuturesItiHmm.Runner -- --smooth <local-input.json>");
    return 2;
}
try
{
    if (training)
    {
        var bytes = File.ReadAllBytes(args[1]);
        var trainingInput = JsonSerializer.Deserialize<TrainingInput>(bytes, json)
            ?? throw new ArgumentException("Training input requires StateCount and Segments.");
        ArgumentNullException.ThrowIfNull(trainingInput.Segments);
        var segments = trainingInput.Segments.Select(segment =>
        {
            ArgumentNullException.ThrowIfNull(segment);
            return (IReadOnlyList<HmmObservation>)Array.AsReadOnly(segment.Select(observation =>
            {
                ArgumentNullException.ThrowIfNull(observation);
                return new HmmObservation(observation.EventSymbol, observation.ContextSymbol, observation.Continuous, observation.Observed);
            }).ToArray());
        }).ToArray();
        var fit = HmmTrainer.Fit(segments, trainingInput.StateCount);
        var attempts = fit.Attempts.Select(attempt => new
        {
            attempt.Seed, Status = attempt.Status.ToString(), attempt.RandomAlgorithm,
            attempt.InitialObservationIndices, attempt.Trace, attempt.Error
        }).ToArray();
        if (fit.Model is null)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { Code = "ModelFitFailed", Attempts = attempts }, json));
            return 1;
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            Mode = "ResearchOnly", Milestone = "C1", fit.Status, SelectedSeed = fit.Selected!.Seed,
            Runtime = Environment.Version.ToString(), InputSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            fit.Options, VarianceFloor = HmmBaumWelch.VarianceFloor, Pseudocount = HmmBaumWelch.Pseudocount,
            fit.ObservationCount, fit.Standardizer, Parameters = ParametersOf(fit.Model), Attempts = attempts,
            Note = "Offline HMM training only; no market replay, supervised target/stop head or trading prediction. Observations must be raw features; the returned training-only standardizer is part of the model."
        }, json));
        return 0;
    }
    var input = JsonSerializer.Deserialize<ResearchInput>(File.ReadAllText(args[smoothing ? 1 : 0]), json)
        ?? throw new ArgumentException("Input must contain a research model and observations.");
    ArgumentNullException.ThrowIfNull(input.Parameters);
    ArgumentNullException.ThrowIfNull(input.Observations);
    var p = input.Parameters;
    var model = new HmmParameters(p.Initial, p.Transitions, p.Events, p.Contexts, p.Means, p.Variances);
    if (smoothing)
    {
        var observations = input.Observations.Select(observation =>
        {
            ArgumentNullException.ThrowIfNull(observation);
            return new HmmObservation(observation.EventSymbol, observation.ContextSymbol, observation.Continuous, observation.Observed);
        }).ToArray();
        var posterior = HmmSmoother.Infer(model, observations);
        var states = Enumerable.Range(0, model.StateCount).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            Mode = "ResearchOnly", Milestone = "C1", TrainingOnly = true,
            posterior.LogLikelihood, posterior.Forward,
            LogBeta = Enumerable.Range(0, observations.Length).Select(t => states.Select(i => posterior.LogBackward(t, i)).ToArray()).ToArray(),
            Gamma = Enumerable.Range(0, observations.Length).Select(t => states.Select(i => posterior.Posterior(t, i)).ToArray()).ToArray(),
            Xi = Enumerable.Range(0, observations.Length - 1).Select(t => states.Select(i => states.Select(j => posterior.TransitionPosterior(t, i, j)).ToArray()).ToArray()).ToArray(),
            Note = "Smoothed posteriors use future observations in this segment: training diagnostics only, never forecast features or trade probabilities."
        }, json));
        return 0;
    }
    var filter = new HmmForwardFilter(model);
    var steps = new List<HmmForwardStep>();
    foreach (var observation in input.Observations)
    {
        ArgumentNullException.ThrowIfNull(observation);
        steps.Add(filter.Observe(new(observation.EventSymbol, observation.ContextSymbol,
            observation.Continuous, observation.Observed)));
    }
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        Mode = "ResearchOnly",
        Milestone = "C0",
        model.StateCount,
        model.ContinuousDimension,
        Note = "Filtered hidden states and next-event probabilities only; no target/stop outcome head or trade prediction is implemented.",
        Steps = steps
    }, json));
    return 0;
}
catch (Exception exception) when (exception is ArgumentException or ArithmeticException or JsonException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new
    {
        Code = exception is HmmNumericalException ? "ModelNumericalFailure" : "InvalidResearchInput",
        exception.Message
    }, json));
    return 1;
}

static ParameterInput ParametersOf(HmmParameters model)
{
    var k = model.StateCount; var d = model.ContinuousDimension;
    return new(Enumerable.Range(0, k).Select(model.Initial).ToArray(),
        Enumerable.Range(0, k).Select(i => Enumerable.Range(0, k).Select(j => model.Transition(i, j)).ToArray()).ToArray(),
        Enumerable.Range(0, k).Select(i => Enumerable.Range(0, 6).Select(e => model.Event(i, e)).ToArray()).ToArray(),
        model.HasContext ? Enumerable.Range(0, k).Select(i => Enumerable.Range(0, 5).Select(c => model.Context(i, c)).ToArray()).ToArray() : null,
        Enumerable.Range(0, k).Select(i => Enumerable.Range(0, d).Select(j => model.Mean(i, j)).ToArray()).ToArray(),
        Enumerable.Range(0, k).Select(i => Enumerable.Range(0, d).Select(j => model.Variance(i, j)).ToArray()).ToArray());
}

internal sealed record ResearchInput(ParameterInput Parameters, ObservationInput[] Observations);
internal sealed record TrainingInput(int StateCount, ObservationInput[][] Segments);
internal sealed record ParameterInput(double[] Initial, double[][] Transitions, double[][] Events,
    double[][]? Contexts = null, double[][]? Means = null, double[][]? Variances = null);
internal sealed record ObservationInput(int EventSymbol, int? ContextSymbol = null,
    double[]? Continuous = null, bool[]? Observed = null);
