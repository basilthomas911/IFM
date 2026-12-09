using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingRunCoordinatorTests
{
    sealed class Ready : IBacktestingControlReadiness, IBacktestingRunAdmissionReadiness
    { public bool IsReady => true; public bool TradingBusinessActivated => false; public bool IsQualified => true; public string? UnavailableReason => null; }
    sealed class Fixture
    {
        internal BacktestingRun Current = new()
        {
            Id = new(Guid.NewGuid()), Generation = 1, Revision = 1, OperationId = Guid.NewGuid(), Stage = BacktestingRunStage.Accepted,
            RequestSha256 = new('a', 64), TargetRegistrySha256 = new('b', 64), InfrastructureInstance = new('c', 32), EvidenceSha256 = new('d', 64)
        };
        internal readonly IActorService Actors = Substitute.For<IActorService>();
        internal readonly IBacktestingRunEffects Effects = Substitute.For<IBacktestingRunEffects>();
        internal readonly List<IBacktestingRunCommand> Commands = [];
        internal Action<IBacktestingRunCommand>? OnCommand;
        internal BacktestingControlGateway Gateway { get; }
        internal BacktestingRunCoordinator Coordinator { get; }
        internal Fixture()
        {
            var ready = new Ready(); Gateway = new(Actors, ready, ready);
            Coordinator = new(Gateway, Actors, Effects);
            Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
                .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(Current.IsTerminal ? null : Current, Current))));
            Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
                .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(Current)));
            Register<RecordSystemAdminBacktestingRunQuiescenceCommand>(); Register<RecordSystemAdminBacktestingRunResetCommand>();
            Register<RecordSystemAdminBacktestingRunPreparationCommand>(); Register<BeginSystemAdminBacktestingReplayCommand>();
            Register<CompleteSystemAdminBacktestingRunCommand>(); Register<RecordSystemAdminBacktestingRunStoppedCommand>(); Register<FailSystemAdminBacktestingRunCommand>();
            Register<StopSystemAdminBacktestingRunCommand>();
            Effects.QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c => Task.FromResult(Proof(c.Arg<BacktestingRunEffect>())));
            Effects.ResetAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c => Task.FromResult(Proof(c.Arg<BacktestingRunEffect>())));
            Effects.PrepareAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c => Task.FromResult(Proof(c.Arg<BacktestingRunEffect>())));
            Effects.ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c => Task.FromResult(Proof(c.Arg<BacktestingRunEffect>())));
        }
        void Register<T>() where T : class, IBacktestingRunCommand =>
            Actors.SendAsync<T, BacktestingRunId>(Arg.Any<T>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>()).Returns(c =>
            {
                var command = c.Arg<T>(); Commands.Add(command);
                var computed = BacktestingRunComputation.Compute(command, Current, DateTimeOffset.UtcNow);
                if (computed.Run is not { } next) throw new InvalidOperationException("Actor rejected test command: " + computed.Rejection);
                Current = next;
                OnCommand?.Invoke(command);
                return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        internal static BacktestingRunEffectReceipt Proof(BacktestingRunEffect e) =>
            new(e.Run.Id.Value, e.Run.Generation, e.OperationId, e.Run.TargetRegistrySha256, new('e', 64), "Controlled lifecycle proof only; no trading workers.");
    }

    [Fact]
    public async Task ReplayCannotRunUntilPreparationAndReplayAdmissionAreCommitted()
    {
        var f = new Fixture();
        foreach (var stage in new[] { BacktestingRunStage.Quiesced, BacktestingRunStage.Reset, BacktestingRunStage.Prepared, BacktestingRunStage.Replaying })
        {
            Assert.Equal(stage, (await f.Coordinator.AdvanceAsync(f.Current, default)).Stage);
            await f.Effects.DidNotReceive().ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
        }
        Assert.Equal(BacktestingRunStage.Completed, (await f.Coordinator.AdvanceAsync(f.Current, default)).Stage);
        await f.Effects.Received(1).ReplayAndDrainAsync(Arg.Is<BacktestingRunEffect>(e => e.Run.Stage == BacktestingRunStage.Replaying && e.Run.Revision == 5), Arg.Any<CancellationToken>());
        Assert.Equal(5, f.Commands.Count);
    }

    [Theory]
    [InlineData(BacktestingRunStage.Accepted)] [InlineData(BacktestingRunStage.Quiesced)] [InlineData(BacktestingRunStage.Reset)]
    [InlineData(BacktestingRunStage.Prepared)] [InlineData(BacktestingRunStage.Replaying)] [InlineData(BacktestingRunStage.Stopping)]
    public async Task ControllerRecoveryQuiescesAndFailsEveryInterruptedStageWithoutReplayOrReset(BacktestingRunStage stage)
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = stage };
        Assert.Equal(BacktestingRunStage.Failed, (await f.Coordinator.RecoverAsync(f.Current, default)).Stage);
        await f.Effects.Received(1).QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
        await f.Effects.DidNotReceive().ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
        await f.Effects.DidNotReceive().ResetAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
        Assert.Contains("replay was not resumed", f.Current.Detail);
    }

    [Fact]
    public async Task DuplicateNotificationDoesNotRepeatTheCommittedExternalStep()
    {
        var f = new Fixture(); var old = f.Current;
        await f.Coordinator.AdvanceAsync(old, default);
        await f.Coordinator.AdvanceAsync(old, default);
        await f.Effects.Received(1).QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
        Assert.Single(f.Commands);
    }

    [Fact]
    public async Task StopWinsOverALatePreparationCallbackAndStillRequiresVerifiedQuiescence()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Reset, Revision = 3 };
        f.Effects.PrepareAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var proof = Fixture.Proof(c.Arg<BacktestingRunEffect>());
            f.Current = f.Current with { Stage = BacktestingRunStage.Stopping, Revision = 4 }; return Task.FromResult(proof);
        });
        Assert.Equal(BacktestingRunStage.Stopping, (await f.Coordinator.AdvanceAsync(f.Current, default)).Stage);
        Assert.Empty(f.Commands);
        Assert.Equal(BacktestingRunStage.Stopped, (await f.Coordinator.AdvanceAsync(f.Current, default)).Stage);
        Assert.IsType<RecordSystemAdminBacktestingRunStoppedCommand>(Assert.Single(f.Commands));
    }

    [Fact]
    public async Task ForeignEvidenceAndFailedQuiescenceNeverMarkStoppedOrReleaseTheActiveSlot()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Stopping };
        f.Effects.QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c =>
            Task.FromResult(Fixture.Proof(c.Arg<BacktestingRunEffect>()) with { Generation = 99 }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.AdvanceAsync(f.Current, default));
        Assert.Empty(f.Commands); Assert.Equal(BacktestingRunStage.Stopping, f.Current.Stage);
        f.Effects.QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromException<BacktestingRunEffectReceipt>(new IOException("Writer exit is unverified.")));
        await Assert.ThrowsAsync<IOException>(() => f.Coordinator.AdvanceAsync(f.Current, default));
        Assert.Empty(f.Commands);
    }

    [Fact]
    public async Task ReplacedGenerationCannotAuthorizeAnyExternalOperation()
    {
        var f = new Fixture(); var old = f.Current;
        f.Current = f.Current with { Id = new(Guid.NewGuid()), Generation = 2 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.AdvanceAsync(old, default));
        Assert.Empty(f.Effects.ReceivedCalls()); Assert.Empty(f.Commands);
    }

    [Fact]
    public async Task AmbiguousEffectFailureKeepsTheStageAndRepeatsOnlyItsStableOperationIdentity()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Quiesced, Revision = 2 };
        var attempts = new List<Guid>();
        f.Effects.ResetAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var effect = c.Arg<BacktestingRunEffect>(); attempts.Add(effect.OperationId);
            if (attempts.Count == 1) throw new IOException("Lost external acknowledgement after reset.");
            return Task.FromResult(Fixture.Proof(effect));
        });
        await Assert.ThrowsAsync<IOException>(() => f.Coordinator.AdvanceAsync(f.Current, default));
        Assert.Empty(f.Commands);
        Assert.Equal(BacktestingRunStage.Reset, (await f.Coordinator.AdvanceAsync(f.Current, default)).Stage);
        Assert.Equal(attempts[0], attempts[1]); Assert.Single(f.Commands);
    }

    [Fact]
    public async Task PhysicalSupervisorRecoversAnExistingReplayWithoutStartingItAgain()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Replaying, Revision = 5 };
        using var shutdown = new CancellationTokenSource();
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.OnCommand = c => { if (c is FailSystemAdminBacktestingRunCommand) failed.TrySetResult(); };
        var supervisor = new BacktestingRunSupervisor(f.Gateway, f.Coordinator, TimeSpan.FromMilliseconds(5));
        var running = supervisor.RunAsync(shutdown.Token);
        try
        {
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(2)); Assert.Equal(BacktestingRunStage.Failed, f.Current.Stage);
            await f.Effects.DidNotReceive().ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
        }
        finally { shutdown.Cancel(); await running.WaitAsync(TimeSpan.FromSeconds(2)); }
    }

    [Fact]
    public async Task OrdinaryWorkerFailurePreservesItsCauseOnlyAfterActualQuiescence()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Replaying, Revision = 5 };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Effects.QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(async call =>
        { await release.Task; return Fixture.Proof(call.Arg<BacktestingRunEffect>()); });
        var failure = f.Coordinator.FailAsync(f.Current, "REPLAY.NO_COVERAGE: synthetic missing archive", default);
        Assert.False(failure.IsCompleted); Assert.Empty(f.Commands);
        release.SetResult(); var run = await failure;
        Assert.Equal(BacktestingRunStage.Failed, run.Stage); Assert.Contains("REPLAY.NO_COVERAGE", run.Detail);
        Assert.DoesNotContain("Interrupted controller", run.Detail);
        await f.Effects.DidNotReceive().ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SupervisorRetainsTheValidatedStructuredWorkerFailureInsteadOfClaimingControllerInterruption()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Completed };
        using var shutdown = new CancellationTokenSource();
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.OnCommand = command => { if (command is FailSystemAdminBacktestingRunCommand) failed.TrySetResult(); };
        f.Effects.ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var run = call.Arg<BacktestingRunEffect>().Run;
            return Task.FromException<BacktestingRunEffectReceipt>(new BacktestingWorkerProcessFailure(new(1, run.Id.Value, run.Generation,
                run.RequestSha256, run.TargetRegistrySha256, "REPLAY.NO_COVERAGE", "Synthetic fixture source is absent.")));
        });
        var supervisor = new BacktestingRunSupervisor(f.Gateway, f.Coordinator, TimeSpan.FromMilliseconds(5));
        var running = supervisor.RunAsync(shutdown.Token);
        try
        {
            Assert.True(supervisor.RecoveryCompleted);
            f.Current = f.Current with { Stage = BacktestingRunStage.Replaying, Revision = 5 };
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(BacktestingRunStage.Failed, f.Current.Stage);
            Assert.Contains("REPLAY.NO_COVERAGE", f.Current.Detail); Assert.Contains("Synthetic fixture source is absent.", f.Current.Detail);
            Assert.DoesNotContain("Interrupted controller", f.Current.Detail);
        }
        finally { shutdown.Cancel(); await running.WaitAsync(TimeSpan.FromSeconds(2)); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhysicalStopCancelsAndJoinsReplayBeforeVerifiedQuiescenceAndStoppedCommit(bool hostShutdown)
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Completed };
        using var shutdown = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<BacktestingRunEffectReceipt> Replay(BacktestingRunEffect effect, CancellationToken token)
        {
            entered.SetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); return Fixture.Proof(effect); }
            finally { exited.SetResult(); }
        }
        f.Effects.ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>())
            .Returns(c => Replay(c.Arg<BacktestingRunEffect>(), c.Arg<CancellationToken>()));
        f.Effects.QuiesceAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(c =>
        { Assert.True(exited.Task.IsCompletedSuccessfully); return Task.FromResult(Fixture.Proof(c.Arg<BacktestingRunEffect>())); });
        f.OnCommand = c => { if (c is RecordSystemAdminBacktestingRunStoppedCommand) stopped.TrySetResult(); };
        var supervisor = new BacktestingRunSupervisor(f.Gateway, f.Coordinator, TimeSpan.FromMilliseconds(5));
        var running = supervisor.RunAsync(shutdown.Token);
        try
        {
            Assert.True(supervisor.RecoveryCompleted);
            f.Current = f.Current with { Stage = BacktestingRunStage.Replaying, Revision = 5 };
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            if (hostShutdown) shutdown.Cancel();
            else f.Current = f.Current with { Stage = BacktestingRunStage.Stopping, Revision = 6 };
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(BacktestingRunStage.Stopped, f.Current.Stage);
            Assert.DoesNotContain(f.Commands, c => c is CompleteSystemAdminBacktestingRunCommand);
        }
        finally { shutdown.Cancel(); await running.WaitAsync(TimeSpan.FromSeconds(2)); }
    }

    [Fact]
    public async Task AnOperationIgnoringCancellationKeepsStoppingAndCannotBeReportedStopped()
    {
        var f = new Fixture(); f.Current = f.Current with { Stage = BacktestingRunStage.Completed };
        using var shutdown = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<BacktestingRunEffectReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Effects.ReplayAndDrainAsync(Arg.Any<BacktestingRunEffect>(), Arg.Any<CancellationToken>()).Returns(_ =>
        { entered.SetResult(); return release.Task; });
        var supervisor = new BacktestingRunSupervisor(f.Gateway, f.Coordinator, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(30));
        var running = supervisor.RunAsync(shutdown.Token);
        try
        {
            f.Current = f.Current with { Stage = BacktestingRunStage.Replaying, Revision = 5 };
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            f.Current = f.Current with { Stage = BacktestingRunStage.Stopping, Revision = 6 };
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => running.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal("BACKTEST.CONTROLLER.OPERATION_EXIT_UNVERIFIED", failure.Message);
            Assert.Equal(BacktestingRunStage.Stopping, f.Current.Stage);
            Assert.DoesNotContain(f.Commands, c => c is RecordSystemAdminBacktestingRunStoppedCommand or FailSystemAdminBacktestingRunCommand);
            Assert.DoesNotContain(f.Effects.ReceivedCalls(), c => c.GetMethodInfo().Name == nameof(IBacktestingRunEffects.QuiesceAsync));
        }
        finally { release.TrySetCanceled(); shutdown.Cancel(); }
    }
}
