using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using Xunit;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class FuturesItiResidentCoordinatorTests
{
    [Fact]
    public async Task Concurrent_actor_operations_share_one_serialized_database_session()
    {
        var resource = new Session();
        await using var owner = await Open(resource);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = false;
        var first = owner.ExecuteAsync(async (_, _) =>
        {
            entered.SetResult();
            await release.Task;
            return 1;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = owner.ExecuteAsync((_, _) =>
        {
            secondEntered = true;
            return Task.FromResult(2);
        });
        Assert.False(secondEntered);
        release.SetResult();
        Assert.Equal(new[] { 1, 2 }, await Task.WhenAll(first, second));
        Assert.Equal(2, owner.Transactions);
    }

    [Fact]
    public async Task Disposal_waits_for_active_work_and_releases_the_session_once()
    {
        var resource = new Session();
        var owner = await Open(resource);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = owner.ExecuteAsync(async (_, _) => { await release.Task; return true; });
        var stop = owner.DisposeAsync().AsTask();
        Assert.False(stop.IsCompleted);
        Assert.False(owner.IsOwned);
        Assert.Equal(0, resource.Disposals);
        release.SetResult();
        await active;
        await stop.WaitAsync(TimeSpan.FromSeconds(5));
        await owner.DisposeAsync();
        Assert.Equal(1, resource.Disposals);
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync((_, _) => Task.FromResult(true)));
    }

    [Fact]
    public async Task Failed_heartbeat_stops_admission_without_reopening_the_database()
    {
        var resource = new Session { FailProbe = true };
        await using var owner = await Open(resource);
        await resource.Probed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (owner.IsOwned) await Task.Delay(10, deadline.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync((_, _) => Task.FromResult(true)));
        Assert.Equal(0, resource.Executions);
    }

    [Fact]
    public async Task Invalidated_commit_session_cannot_acknowledge_later_actor_work()
    {
        var resource = new Session();
        await using var owner = await Open(resource);
        resource.IsUsable = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync((_, _) => Task.FromResult(true)));
        Assert.False(owner.IsOwned);
        Assert.Equal(0, resource.Executions);
    }

    [Fact]
    public async Task Deferred_recovery_enumeration_checks_ownership_when_it_actually_starts()
    {
        var resource = new Session();
        var owner = await Open(resource);
        var pending = owner.ReadPendingAsync();
        await owner.DisposeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in pending) { }
        });
        Assert.Equal(0, resource.Executions);
    }

    static Task<FuturesItiResidentCoordinator> Open(Session session)
    {
        var database = Substitute.For<IEventSourceActorDbContext>();
        database.OpenResidentSessionAsync(FuturesItiResidentCoordinator.Fence, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEventSourceResidentSession>(session));
        return FuturesItiResidentCoordinator.OpenAsync(database);
    }

    sealed class Session : IEventSourceResidentSession
    {
        public bool IsUsable { get; set; } = true;
        public int BackendProcessId => 1;
        public string JournalNamespace => "isolated-unit-session";
        public int Executions { get; private set; }
        public int Disposals { get; private set; }
        public bool FailProbe { get; init; }
        public TaskCompletionSource Probed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction, CancellationToken, Task<T>> operation, CancellationToken token)
        {
            Executions++;
            return await operation(null!, token);
        }
        public Task ProbeAsync(CancellationToken token)
        {
            Probed.TrySetResult();
            return FailProbe ? Task.FromException(new IOException("Injected connection loss")) : Task.CompletedTask;
        }
        public ValueTask DisposeAsync()
        {
            Disposals++;
            IsUsable = false;
            return ValueTask.CompletedTask;
        }
    }
}
