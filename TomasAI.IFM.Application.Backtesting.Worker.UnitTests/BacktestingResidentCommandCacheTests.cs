using NSubstitute;
using TomasAI.IFM.Application.EventSourcing.Command;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Process-local cache partition tests; mocked persistence, no database or trading execution.
public sealed class BacktestingResidentCommandCacheTests
{
    [Fact]
    public async Task Same_command_identity_is_accepted_in_each_private_run_but_only_once_within_it()
    {
        await using var first = Scope("first"); await using var second = Scope("second");
        DbConnectionScope? selected = first; var accessor = Accessor(() => selected);
        var db = Database(); var coordinator = new CommandAuditCoordinator(db, null, null, accessor);
        var command = Command(Guid.NewGuid());
        Assert.True((await coordinator.TryReserveAsync(command)).Accepted);
        Assert.False((await coordinator.TryReserveAsync(command)).Accepted);
        selected = second;
        Assert.True((await coordinator.TryReserveAsync(command)).Accepted);
        Assert.False((await coordinator.TryReserveAsync(command)).Accepted);
        selected = first;
        Assert.False((await coordinator.TryReserveAsync(command)).Accepted);
        await db.Received(2).TryInsertCommandAuditAsync(Arg.Any<CommandAuditEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Changed_payload_conflicts_only_with_the_original_private_run()
    {
        await using var first = Scope("first"); await using var second = Scope("second");
        DbConnectionScope? selected = first; var coordinator = new CommandAuditCoordinator(Database(), null, null, Accessor(() => selected));
        var command = Command(Guid.NewGuid());
        Assert.True((await coordinator.TryReserveAsync(command)).Accepted);
        var changed = command with { ExpectedFingerprint = "other-private-run" };
        await Assert.ThrowsAsync<CommandAuditPayloadConflictException>(() => coordinator.TryReserveAsync(changed).AsTask());
        selected = second; Assert.True((await coordinator.TryReserveAsync(changed)).Accepted);
        selected = first; Assert.False((await coordinator.TryReserveAsync(command)).Accepted);
    }

    [Fact]
    public async Task Preparse_reservations_cannot_be_consumed_by_another_private_run()
    {
        await using var first = Scope("first"); await using var second = Scope("second");
        DbConnectionScope? selected = first; var db = Database();
        db.TryInsertCommandLogAsync(Arg.Any<TomasAI.IFM.Shared.EventSourcing.ICommand>(), Arg.Any<DateTime>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        var coordinator = new CommandAuditCoordinator(db, null, null, Accessor(() => selected)); var command = Command(Guid.NewGuid());
        await coordinator.InsertCommandLogAsync(command, DateTime.UtcNow, "original-preparse-payload");
        selected = second; Assert.True((await coordinator.TryReserveAsync(command)).Accepted);
        selected = first; Assert.True((await coordinator.TryReserveAsync(command)).Accepted);
        Assert.False((await coordinator.TryReserveAsync(command)).Accepted);
        await db.Received(1).TryInsertCommandAuditAsync(Arg.Any<CommandAuditEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task One_private_run_reservation_does_not_join_another_runs_inflight_command()
    {
        await using var first = Scope("first"); await using var second = Scope("second");
        DbConnectionScope? selected = first; var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var db = Substitute.For<IEventSourceActorDbContext>();
        db.TryInsertCommandAuditAsync(Arg.Any<CommandAuditEnvelope>(), Arg.Any<CancellationToken>())
            .Returns(_ => ReferenceEquals(selected, first) ? new ValueTask<bool>(pending.Task) : ValueTask.FromResult(true));
        var coordinator = new CommandAuditCoordinator(db, null, null, Accessor(() => selected)); var command = Command(Guid.NewGuid());
        var firstReservation = coordinator.TryReserveAsync(command).AsTask();
        selected = second;
        Assert.True((await coordinator.TryReserveAsync(command)).Accepted); Assert.False(firstReservation.IsCompleted);
        pending.TrySetResult(true); Assert.True((await firstReservation).Accepted);
    }

    [Fact]
    public async Task Scoped_coordinator_has_no_unscoped_fallback_and_refuses_disposed_state()
    {
        var scope = Scope("first"); DbConnectionScope? selected = null;
        var coordinator = new CommandAuditCoordinator(Database(), null, null, Accessor(() => selected)); var command = Command(Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.TryReserveAsync(command).AsTask());
        selected = scope; Assert.True((await coordinator.TryReserveAsync(command)).Accepted);
        await scope.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.TryReserveAsync(command).AsTask());
    }

    [Fact]
    public async Task Broker_order_projection_is_partitioned_for_identical_seed_ids_and_released_with_its_scope()
    {
        await using var first = Scope("first"); await using var second = Scope("second");
        DbConnectionScope? selected = first; var store = BrokerOrderReadStore.CreateScoped(Accessor(() => selected));
        var id = new BrokerOrderId(new(new(1, 1, 1), Guid.NewGuid()), Guid.NewGuid());
        var a = new BrokerOrderDefinition { Id = id, Revision = 1, DispatchDetail = "first" };
        var b = a with { Revision = 2, DispatchDetail = "second" };
        store.Set(a); selected = second;
        Assert.False(store.TryGet(id, out _)); Assert.Empty(store.List(id.Execution.TradeOrder));
        store.Set(b); Assert.Same(b, Assert.Single(store.List(id.Execution.TradeOrder)));
        selected = first; Assert.True(store.TryGet(id, out var actual)); Assert.Same(a, actual);
        await first.DisposeAsync(); Assert.Throws<ObjectDisposedException>(() => store.TryGet(id, out _));
        selected = second; Assert.True(store.TryGet(id, out actual)); Assert.Same(b, actual);
        selected = null; Assert.Throws<InvalidOperationException>(() => store.TryGet(id, out _));
    }

    [Fact]
    public async Task Ordinary_command_coordinator_and_order_store_keep_existing_unscoped_behavior()
    {
        var coordinator = new CommandAuditCoordinator(Database()); var command = Command(Guid.NewGuid());
        Assert.True((await coordinator.TryReserveAsync(command)).Accepted); Assert.False((await coordinator.TryReserveAsync(command)).Accepted);
        var store = new BrokerOrderReadStore(); var id = new BrokerOrderId(new(new(1, 1, 1), Guid.NewGuid()), Guid.NewGuid());
        var order = new BrokerOrderDefinition { Id = id }; store.Set(order);
        Assert.True(store.TryGet(id, out var actual)); Assert.Same(order, actual);
    }

    static ApplySignalStartupPlanCommand Command(Guid id) => new()
    {
        CommandId = id, EntityId = new(id), RunId = id,
        Subject = new(ActorType.Command, "ParameterStartupCommand", "ApplySignalStartupPlan", id.ToString("N"))
    };
    static IEventSourceActorDbContext Database()
    {
        var db = Substitute.For<IEventSourceActorDbContext>();
        db.TryInsertCommandAuditAsync(Arg.Any<CommandAuditEnvelope>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult(true)); return db;
    }
    static IDbConnectionScopeAccessor Accessor(Func<DbConnectionScope?> selected)
    {
        var accessor = Substitute.For<IDbConnectionScopeAccessor>();
        accessor.RequireCurrent().Returns(_ => selected() ?? throw new InvalidOperationException("No explicit test Run selected.")); return accessor;
    }
    static DbConnectionScope Scope(string name)
    {
        var settings = new DbConnectionSettings(); settings.Add("PortfolioDbConnection", "Host=127.0.0.1;Database=ifm_cache_test_" + name, "System.Data.Postgres");
        return new(Guid.NewGuid(), settings, ["PortfolioDbConnection"]);
    }
}
