using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Exercises the production-used orchestration boundary, not a source
/// text check or a second implementation of host ordering.</summary>
public sealed class ReplayApplicationStartupGateTests
{
    [Fact]
    public void Backtesting_audit_override_binds_the_opt_in_without_changing_batch_or_payload_limits()
    {
        var normal = new TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit.CommandAuditPersistenceOptions();
        Assert.False(normal.DrainOnlyAvailableCommands);
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection([ReplayApplicationHost.CommandAuditPersistenceOverride]);
        var replay = configuration.GetSection("CommandAuditPersistence")
            .Get<TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit.CommandAuditPersistenceOptions>()!.Validate();
        Assert.True(replay.DrainOnlyAvailableCommands);
        Assert.Equal(normal.MaximumCommandsPerBatch, replay.MaximumCommandsPerBatch);
        Assert.Equal(normal.MaximumBatchBytes, replay.MaximumBatchBytes);
        Assert.Equal(normal.MaximumCommandPayloadBytes, replay.MaximumCommandPayloadBytes);
        Assert.Equal(normal.WriteMode, replay.WriteMode);
        configuration[ReplayApplicationHost.CommandAuditPersistenceOverride.Key] = "false";
        Assert.False(configuration.GetSection("CommandAuditPersistence")
            .Get<TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit.CommandAuditPersistenceOptions>()!.DrainOnlyAvailableCommands);
    }

    [Fact]
    public async Task RejectedSourcePreflightCannotStartHostedActorsApplicationHistoryCapitalOrReady()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var clock = new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-03T23:00:00Z"), new(Guid.NewGuid(), 1));
        var run = Substitute.For<IReplayApplicationRun>(); var calls = new List<string>();
        var original = new InvalidDataException("BACKTEST.SESSION_PLAN.TEST_REJECTION");
        run.PrepareSourcesAsync(services, clock, Arg.Any<CancellationToken>()).Returns(Task.FromException(original));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReplayApplicationStartupGate.RunAsync(run, services, clock,
            () => { calls.AddRange(["hosted actors", "StartApplication/history", "capital", "Ready"]); return Task.CompletedTask; }, default));
        Assert.Same(original, error);
        await ReplayApplicationStartupGate.StopStartedHostAsync(false,
            () => { calls.Add("resolve actors"); return Task.CompletedTask; },
            () => { calls.Add("resolve supervisor"); return Task.CompletedTask; },
            () => { calls.Add("stop unstarted host"); return Task.CompletedTask; });
        Assert.Empty(calls); Assert.Equal(DateTimeOffset.Parse("2026-11-03T23:00:00Z"), clock.GetUtcNow());
    }

    [Fact]
    public async Task PreparationCompletionIsAwaitedBeforeTheRealHostBodyAndStartedCleanupOrderIsPreserved()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var clock = new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-03T23:00:00Z"), new(Guid.NewGuid(), 1));
        var run = Substitute.For<IReplayApplicationRun>(); var calls = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        run.PrepareSourcesAsync(services, clock, Arg.Any<CancellationToken>()).Returns(done.Task);
        var startup = ReplayApplicationStartupGate.RunAsync(run, services, clock,
            () => { calls.Add("host"); return Task.CompletedTask; }, default);
        Assert.False(startup.IsCompleted); Assert.Empty(calls); done.SetResult(); await startup;
        await ReplayApplicationStartupGate.StopStartedHostAsync(true,
            () => { calls.Add("actors"); return Task.CompletedTask; },
            () => { calls.Add("supervisor"); return Task.CompletedTask; },
            () => { calls.Add("host stopped"); return Task.CompletedTask; });
        Assert.Equal(new[] { "host", "actors", "supervisor", "host stopped" }, calls);
        await run.Received(1).PrepareSourcesAsync(services, clock, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CancelledSourcePreparationCannotEnterTheHostBody()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var clock = new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-03T23:00:00Z"), new(Guid.NewGuid(), 1));
        var run = Substitute.For<IReplayApplicationRun>(); using var cancel = new CancellationTokenSource();
        run.PrepareSourcesAsync(services, clock, Arg.Any<CancellationToken>()).Returns(call => Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>()));
        var started = false;
        var startup = ReplayApplicationStartupGate.RunAsync(run, services, clock, () => { started = true; return Task.CompletedTask; }, cancel.Token);
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => startup); Assert.False(started);
    }
}
