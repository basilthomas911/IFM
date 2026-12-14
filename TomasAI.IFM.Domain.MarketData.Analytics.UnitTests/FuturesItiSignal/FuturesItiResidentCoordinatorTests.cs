using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using Xunit;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class FuturesItiResidentCoordinatorTests
{
    [Theory]
    [InlineData("Valid")]
    [InlineData("Missing")]
    [InlineData("WrongOrdinal")]
    [InlineData("WrongEpoch")]
    [InlineData("Unfrozen")]
    [InlineData("NoBridge")]
    public async Task Recovery_reads_only_contiguous_original_tail_behind_a_proven_bridge(string fault)
    {
        const string stream = "daily-tail";
        var prior = Guid.NewGuid(); var next = Guid.NewGuid(); var at = DateTime.UtcNow;
        var database = Substitute.For<IEventSourceActorDbContext>();
        database.OpenResidentSessionAsync(FuturesItiResidentCoordinator.Fence, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEventSourceResidentSession>(new Session()));
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands.GenerateFuturesItiSignalCommand Command(Guid epoch, long ordinal) => new()
        {
            InputsFrozen = true, VerifiedEpochStart = ordinal == 1,
            SourceCursor = new("GLBX.MDP3", 1, 123, epoch, ordinal, ordinal, at, at)
        };
        TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiStoredInput Row(long id,
            TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands.GenerateFuturesItiSignalCommand command)
            => new(id, stream, FuturesItiJournalEnvelope.Encode(command));
        database.ReadOriginalFuturesItiSourceAsync(Arg.Any<EnlistedEventTransaction>(), stream, prior, 100, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiStoredInput>>([Row(100, Command(prior, 100))]));
        database.ReadOriginalFuturesItiSourceAsync(Arg.Any<EnlistedEventTransaction>(), stream, next, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiStoredInput>>([Row(101, Command(next, 1))]));
        database.ReadFuturesItiEpochSuccessorAsync(Arg.Any<EnlistedEventTransaction>(), stream, prior, 100, 100, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Guid?>(fault == "NoBridge" ? null : next));
        var rows = Enumerable.Range(11, 64).Select(i => Row(i, Command(prior, i))).ToArray();
        if (fault == "Missing") rows = rows[..^1];
        if (fault == "WrongOrdinal") rows[5] = Row(16, Command(prior, 17));
        if (fault == "WrongEpoch") rows[5] = Row(16, Command(next, 16));
        if (fault == "Unfrozen") rows[5] = Row(16, Command(prior, 16) with { InputsFrozen = false });
        database.ReadOriginalFuturesItiRangeAsync(Arg.Any<EnlistedEventTransaction>(), stream, prior, 10, 100, 64, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiStoredInput>>(rows));
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(database);
        if (fault is "Valid" or "NoBridge")
        {
            var restored = await owner.ReadSealedTailAsync(stream, prior, 10, 100, next, CancellationToken.None);
            Assert.Equal(fault == "Valid" ? 64 : 0, restored.Count);
            if (restored.Count > 0) { Assert.Equal(11, restored[0].SourceCursor!.Ordinal); Assert.Equal(74, restored[^1].SourceCursor!.Ordinal); }
        }
        else await Assert.ThrowsAsync<InvalidDataException>(() => owner.ReadSealedTailAsync(stream, prior, 10, 100, next, CancellationToken.None));
        await database.DidNotReceive().BridgeFuturesItiEpochAsync(Arg.Any<EnlistedEventTransaction>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
    [Theory]
    [InlineData("Valid", true)]
    [InlineData("MissingBridge", false)]
    [InlineData("WrongSuccessor", false)]
    [InlineData("Unverified", false)]
    [InlineData("WrongInstrument", false)]
    [InlineData("WrongOrdinal", false)]
    [InlineData("MissingOriginal", false)]
    [InlineData("TimeReversed", false)]
    public async Task Native_restart_proof_requires_exact_original_boundary_and_committed_bridge(string fault, bool accepted)
    {
        const string stream = "original-daily-stream";
        var prior = Guid.NewGuid(); var next = Guid.NewGuid(); var at = DateTime.UtcNow;
        var old = new TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesItiSourceCursor("GLBX.MDP3", 1, 123, prior, 73, 73, at, at);
        var fresh = old with { Epoch = next, Ordinal = fault == "WrongOrdinal" ? 2 : 1,
            InstrumentId = fault == "WrongInstrument" ? 124 : 123, EventAtUtc = fault == "TimeReversed" ? at.AddSeconds(-1) : at.AddSeconds(1) };
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands.GenerateFuturesItiSignalCommand Command(TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesItiSourceCursor cursor) => new()
            { InputsFrozen = true, SourceCursor = cursor, VerifiedEpochStart = fault != "Unverified" };
        var database = Substitute.For<IEventSourceActorDbContext>(); var resource = new Session();
        database.OpenResidentSessionAsync(FuturesItiResidentCoordinator.Fence, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEventSourceResidentSession>(resource));
        database.ReadOriginalFuturesItiSourceAsync(Arg.Any<EnlistedEventTransaction>(), stream, prior, 73, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiStoredInput>>(
                [new(17, stream, FuturesItiJournalEnvelope.Encode(Command(old)))]));
        database.ReadOriginalFuturesItiSourceAsync(Arg.Any<EnlistedEventTransaction>(), stream, next, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiStoredInput>>(fault == "MissingOriginal" ? [] :
                [new(19, stream, FuturesItiJournalEnvelope.Encode(Command(fresh)))]));
        database.ReadFuturesItiEpochSuccessorAsync(Arg.Any<EnlistedEventTransaction>(), stream, prior, 73, 17, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Guid?>(fault == "MissingBridge" ? null : fault == "WrongSuccessor" ? Guid.NewGuid() : next));
        await using var owner = await FuturesItiResidentCoordinator.OpenAsync(database);
        Assert.Equal(accepted, await owner.ProveEpochHandoffAsync(stream, prior, 73, next, CancellationToken.None));
        await database.DidNotReceive().BridgeFuturesItiEpochAsync(Arg.Any<EnlistedEventTransaction>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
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
