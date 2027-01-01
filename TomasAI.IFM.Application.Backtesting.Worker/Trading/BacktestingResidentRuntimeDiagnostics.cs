using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Recorded only at actual lifetime operations, never per source row or evaluation.</summary>
public enum BacktestingResidentRuntimeOperation
{
    GraphConstructed, GraphStarted, GraphStopped, GraphDisposed,
    ContainerConstructed, ActorConstructed, ActorStarted, ActorStopped, ActorDisposed, ActorReset,
    ConnectionOwnerCreated, ConnectionOwnerDisposed
}

public sealed record BacktestingResidentRuntimeObject(string Role, string Type, long ObjectId);
public sealed record BacktestingResidentRuntimeSnapshot(
    Guid RuntimeId, int ProcessId, string Boundary,
    ImmutableArray<BacktestingResidentRuntimeObject> Infrastructure,
    ImmutableArray<BacktestingResidentRuntimeObject> Actors,
    ImmutableDictionary<BacktestingResidentRuntimeOperation, long> Operations);

/// <summary>One application-owned observer for boundary-only identity and lifecycle evidence.
/// Capture never resolves services, constructs actors, starts owners or infers financial closure.</summary>
public sealed class BacktestingResidentRuntimeDiagnostics
{
    sealed record Identity(long Value);
    static readonly ConditionalWeakTable<object, Identity> identities = new();
    static long nextIdentity;
    readonly object sync = new();
    readonly Dictionary<BacktestingResidentRuntimeOperation, long> operations = [];
    public Guid RuntimeId { get; } = Guid.NewGuid();

    public void Record(BacktestingResidentRuntimeOperation operation, object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!Enum.IsDefined(operation)) throw new ArgumentOutOfRangeException(nameof(operation));
        _ = ObjectId(instance);
        lock (sync) operations[operation] = checked(operations.GetValueOrDefault(operation) + 1);
    }

    /// <param name="executor">The actual execution instance used by the financial binding.
    /// It is required even when it is outside supervisor.Children; do not resolve a replacement.</param>
    /// <param name="connectionOwners">Actual long-lived managers/pools under stable role names.
    /// No credentials or connection strings are recorded.</param>
    public BacktestingResidentRuntimeSnapshot Capture(string boundary, object graph, object container,
        object supervisor, IEnumerable<object> supervisedActors, EsDailyTradeExecutionCommandActor executor,
        IReadOnlyDictionary<string, object> connectionOwners)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(boundary);
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(supervisor); ArgumentNullException.ThrowIfNull(supervisedActors);
        ArgumentNullException.ThrowIfNull(executor); ArgumentNullException.ThrowIfNull(connectionOwners);
        var actors = supervisedActors.ToArray();
        if (actors.Any(a => a is null) || actors.Distinct(ReferenceEqualityComparer.Instance).Count() != actors.Length)
            throw new InvalidOperationException("BACKTEST.RESIDENT.ACTOR_POPULATION_DUPLICATE_OR_NULL");
        if (actors.Any(a => a is EsDailyTradeExecutionCommandActor && !ReferenceEquals(a, executor)))
            throw new InvalidOperationException("BACKTEST.RESIDENT.EXTRA_EXECUTOR_INSTANCE");
        if (!actors.Contains(executor, ReferenceEqualityComparer.Instance)) actors = [.. actors, executor];
        var population = actors.Select(a => Describe(ReferenceEquals(a, executor) ? "Executor" : "Actor", a))
            .OrderBy(a => a.Type, StringComparer.Ordinal).ThenBy(a => a.ObjectId).ToImmutableArray();
        var infrastructure = new List<BacktestingResidentRuntimeObject>
        { Describe("Graph", graph), Describe("Container", container), Describe("Supervisor", supervisor) };
        foreach (var pair in connectionOwners.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pair.Key); ArgumentNullException.ThrowIfNull(pair.Value);
            infrastructure.Add(Describe("Connection/" + pair.Key, pair.Value));
        }
        ImmutableDictionary<BacktestingResidentRuntimeOperation, long> counts;
        lock (sync) counts = Enum.GetValues<BacktestingResidentRuntimeOperation>()
            .ToImmutableDictionary(kind => kind, kind => operations.GetValueOrDefault(kind));
        return new(RuntimeId, Environment.ProcessId, boundary, infrastructure.ToImmutableArray(), population, counts);
    }

    /// <summary>A warm Run must retain the exact population and perform no lifecycle work.
    /// Starting/completing isolated Run state is not an actor/runtime operation.</summary>
    public static void RequireUnchanged(BacktestingResidentRuntimeSnapshot baseline, BacktestingResidentRuntimeSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(baseline); ArgumentNullException.ThrowIfNull(current);
        RequireExecutor(baseline); RequireExecutor(current);
        if (baseline.RuntimeId != current.RuntimeId || baseline.ProcessId != current.ProcessId)
            throw new InvalidOperationException("BACKTEST.RESIDENT.RUNTIME_REPLACED");
        if (!baseline.Infrastructure.SequenceEqual(current.Infrastructure))
            throw new InvalidOperationException("BACKTEST.RESIDENT.INFRASTRUCTURE_REPLACED");
        if (!baseline.Actors.SequenceEqual(current.Actors))
            throw new InvalidOperationException("BACKTEST.RESIDENT.ACTOR_POPULATION_CHANGED");
        if (Enum.GetValues<BacktestingResidentRuntimeOperation>().Any(kind =>
            baseline.Operations.GetValueOrDefault(kind) != current.Operations.GetValueOrDefault(kind)))
            throw new InvalidOperationException("BACKTEST.RESIDENT.REPEATED_LIFECYCLE_WORK");
    }

    static void RequireExecutor(BacktestingResidentRuntimeSnapshot snapshot)
    {
        var type = typeof(EsDailyTradeExecutionCommandActor).FullName;
        if (snapshot.Actors.Count(a => a.Role == "Executor" && a.Type == type && a.ObjectId > 0) != 1 ||
            snapshot.Actors.Count(a => a.Type == type) != 1)
            throw new InvalidOperationException("BACKTEST.RESIDENT.ACTUAL_EXECUTOR_IDENTITY_REQUIRED");
    }
    static BacktestingResidentRuntimeObject Describe(string role, object instance)
        => new(role, instance.GetType().FullName ?? instance.GetType().Name, ObjectId(instance));
    static long ObjectId(object instance)
        => identities.GetValue(instance, _ => new(Interlocked.Increment(ref nextIdentity))).Value;
}
