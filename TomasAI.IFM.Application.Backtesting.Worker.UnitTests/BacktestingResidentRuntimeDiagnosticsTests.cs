using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Identity/counter checks only. Uninitialized executor objects are never started,
/// invoked or presented as actual financial execution/closure evidence.</summary>
public sealed class BacktestingResidentRuntimeDiagnosticsTests
{
    sealed class Actor;
    static EsDailyTradeExecutionCommandActor Executor()
        => (EsDailyTradeExecutionCommandActor)RuntimeHelpers.GetUninitializedObject(typeof(EsDailyTradeExecutionCommandActor));
    sealed class Fixture
    {
        public readonly BacktestingResidentRuntimeDiagnostics Diagnostics = new();
        public object Graph = new(), Container = new(), Supervisor = new(), Nats = new(), Database = new();
        public readonly Actor Actor = new();
        public readonly EsDailyTradeExecutionCommandActor Executor = BacktestingResidentRuntimeDiagnosticsTests.Executor();
        public BacktestingResidentRuntimeSnapshot Capture(string boundary, EsDailyTradeExecutionCommandActor? executor = null, object[]? actors = null)
            => Diagnostics.Capture(boundary, Graph, Container, Supervisor, actors ?? [Actor], executor ?? Executor,
                new Dictionary<string, object> { ["Nats"] = Nats, ["DatabasePool"] = Database });
    }

    [Fact]
    public void Two_warm_run_boundaries_preserve_exact_objects_and_do_not_add_lifecycle_work()
    {
        var f = new Fixture();
        f.Diagnostics.Record(BacktestingResidentRuntimeOperation.GraphConstructed, f.Graph);
        f.Diagnostics.Record(BacktestingResidentRuntimeOperation.GraphStarted, f.Graph);
        f.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorConstructed, f.Actor);
        f.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorConstructed, f.Executor);
        var ready = f.Capture("Ready");
        var first = f.Capture("ProfitFinanciallyComplete");
        var second = f.Capture("RepeatFinanciallyComplete");
        BacktestingResidentRuntimeDiagnostics.RequireUnchanged(ready, first);
        BacktestingResidentRuntimeDiagnostics.RequireUnchanged(ready, second);
        Assert.Equal(2, second.Operations[BacktestingResidentRuntimeOperation.ActorConstructed]);
        Assert.Equal(ready.Actors.ToArray(), second.Actors.ToArray());
    }

    [Fact]
    public void Executor_outside_supervisor_is_included_exactly_once()
    {
        var f = new Fixture(); var snapshot = f.Capture("Ready");
        Assert.Equal(2, snapshot.Actors.Length);
        Assert.Single(snapshot.Actors, a => a.Role == "Executor");
        var supervised = f.Capture("Ready", actors: [f.Actor, f.Executor]);
        Assert.Equal(snapshot.Actors.ToArray(), supervised.Actors.ToArray());
    }

    [Fact]
    public void Extra_executor_instance_cannot_be_hidden_in_supervisor_population()
    {
        var f = new Fixture();
        Assert.Equal("BACKTEST.RESIDENT.EXTRA_EXECUTOR_INSTANCE",
            Assert.Throws<InvalidOperationException>(() => f.Capture("Ready", actors: [f.Actor, Executor()])).Message);
    }

    [Fact]
    public void Replacing_outside_executor_is_detected_even_when_supervisor_children_are_unchanged()
    {
        var f = new Fixture(); var ready = f.Capture("Ready");
        Assert.Equal("BACKTEST.RESIDENT.ACTOR_POPULATION_CHANGED", Assert.Throws<InvalidOperationException>(() =>
            BacktestingResidentRuntimeDiagnostics.RequireUnchanged(ready, f.Capture("Repeat", executor: Executor()))).Message);
    }

    [Theory]
    [InlineData(BacktestingResidentRuntimeOperation.ActorReset)]
    [InlineData(BacktestingResidentRuntimeOperation.ActorStarted)]
    [InlineData(BacktestingResidentRuntimeOperation.ActorStopped)]
    [InlineData(BacktestingResidentRuntimeOperation.ActorDisposed)]
    [InlineData(BacktestingResidentRuntimeOperation.ActorConstructed)]
    [InlineData(BacktestingResidentRuntimeOperation.GraphConstructed)]
    [InlineData(BacktestingResidentRuntimeOperation.GraphStarted)]
    [InlineData(BacktestingResidentRuntimeOperation.GraphStopped)]
    [InlineData(BacktestingResidentRuntimeOperation.GraphDisposed)]
    [InlineData(BacktestingResidentRuntimeOperation.ContainerConstructed)]
    [InlineData(BacktestingResidentRuntimeOperation.ConnectionOwnerCreated)]
    [InlineData(BacktestingResidentRuntimeOperation.ConnectionOwnerDisposed)]
    public void Same_objects_do_not_mask_repeated_lifecycle_operations(BacktestingResidentRuntimeOperation operation)
    {
        var f = new Fixture(); var ready = f.Capture("Ready");
        f.Diagnostics.Record(operation, f.Actor);
        Assert.Equal("BACKTEST.RESIDENT.REPEATED_LIFECYCLE_WORK", Assert.Throws<InvalidOperationException>(() =>
            BacktestingResidentRuntimeDiagnostics.RequireUnchanged(ready, f.Capture("Repeat"))).Message);
    }

    [Theory]
    [InlineData("Graph")][InlineData("Container")][InlineData("Supervisor")][InlineData("Nats")][InlineData("Database")]
    public void Replaced_infrastructure_owner_is_detected(string owner)
    {
        var f = new Fixture(); var ready = f.Capture("Ready");
        typeof(Fixture).GetField(owner)!.SetValue(f, new object());
        Assert.Equal("BACKTEST.RESIDENT.INFRASTRUCTURE_REPLACED", Assert.Throws<InvalidOperationException>(() =>
            BacktestingResidentRuntimeDiagnostics.RequireUnchanged(ready, f.Capture("Repeat"))).Message);
    }

    [Fact]
    public void New_diagnostics_lifetime_cannot_be_presented_as_same_resident_runtime()
    {
        var f = new Fixture(); var g = new Fixture();
        Assert.Equal("BACKTEST.RESIDENT.RUNTIME_REPLACED", Assert.Throws<InvalidOperationException>(() =>
            BacktestingResidentRuntimeDiagnostics.RequireUnchanged(f.Capture("Ready"), g.Capture("Repeat"))).Message);
    }

    [Fact]
    public void Operation_counts_are_immutable_captured_values_not_live_dictionary_views()
    {
        var f = new Fixture(); var ready = f.Capture("Ready");
        f.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorReset, f.Actor);
        Assert.Equal(0, ready.Operations[BacktestingResidentRuntimeOperation.ActorReset]);
        Assert.Equal(1, f.Capture("AfterReset").Operations[BacktestingResidentRuntimeOperation.ActorReset]);
    }

    [Fact]
    public void Missing_executor_cannot_pass_even_when_both_snapshots_match()
    {
        var f = new Fixture(); var missing = f.Capture("Ready") with { Actors = [] };
        Assert.Equal("BACKTEST.RESIDENT.ACTUAL_EXECUTOR_IDENTITY_REQUIRED", Assert.Throws<InvalidOperationException>(() =>
            BacktestingResidentRuntimeDiagnostics.RequireUnchanged(missing, missing)).Message);
    }

    [Fact]
    public void Duplicate_supervisor_entries_are_not_reported_as_a_valid_population()
    {
        var f = new Fixture();
        Assert.Equal("BACKTEST.RESIDENT.ACTOR_POPULATION_DUPLICATE_OR_NULL", Assert.Throws<InvalidOperationException>(() =>
            f.Capture("Ready", actors: [f.Actor, f.Actor])).Message);
    }
}
