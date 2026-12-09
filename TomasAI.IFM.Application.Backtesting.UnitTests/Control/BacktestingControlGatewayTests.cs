using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingControlGatewayTests
{
    sealed class Ready : IBacktestingControlReadiness { public bool IsReady { get; set; } = true; public bool TradingBusinessActivated { get; set; } }
    sealed class Admission : IBacktestingRunAdmissionReadiness
    { public bool IsQualified { get; set; } = true; public string? UnavailableReason => "BACKTEST.WORKER.NOT_QUALIFIED"; }
    sealed class Fixture
    {
        internal readonly IActorService Actors = Substitute.For<IActorService>();
        internal readonly Ready Ready = new(); internal readonly Admission Admission = new();
        internal readonly PreparedBacktestingControlStart Prepared = new(new(Guid.NewGuid()), 1, Guid.NewGuid(),
            new('a', 64), new('b', 64), new('c', 64), new('d', 32), "Gateway mechanics only; no worker effects installed.");
        internal BacktestingControlGateway Gateway => new(Actors, Ready, Admission);
        internal BacktestingRun Receipt => new() { Id = Prepared.RunId, Generation = Prepared.Generation, OperationId = Prepared.OperationId,
            RequestSha256 = Prepared.RequestSha256, TargetRegistrySha256 = Prepared.TargetRegistrySha256,
            InfrastructureInstance = Prepared.InfrastructureInstance, EvidenceSha256 = Prepared.EvidenceSha256,
            Revision = 1, Stage = BacktestingRunStage.Accepted };
        internal Fixture()
        {
            Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(Arg.Any<GetSystemAdminBacktestingOperationQuery>(), Arg.Any<CancellationToken>())
                .Returns(ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceFailed<BacktestingRun>(404, "BACKTEST.OPERATION.NOT_FOUND")));
            Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
                .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(Receipt)));
            Actors.SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>())
                .Returns(ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(Guid.NewGuid())));
        }
    }
    [Fact]
    public async Task UnbootstrappedControlRejectsBeforeSendingAnyActorMessage()
    {
        var f = new Fixture(); f.Ready.IsReady = false;
        var error = await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.GetStatusAsync(default));
        Assert.Equal(503, error.Status); Assert.Empty(f.Actors.ReceivedCalls());
    }
    [Fact]
    public async Task NewStartRequiresQualifiedEffectsAndDoesNotAcceptOnAQueryFailure()
    {
        var f = new Fixture(); f.Admission.IsQualified = false;
        var error = await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.AcceptPreparedStartAsync(f.Prepared, default));
        Assert.Equal(503, error.Status);
        await f.Actors.DidNotReceive().SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>());
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(Arg.Any<GetSystemAdminBacktestingOperationQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceFailed<BacktestingRun>(503, "Control store unavailable")));
        error = await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.AcceptPreparedStartAsync(f.Prepared, default));
        Assert.Equal("Control store unavailable", error.Message);
    }
    [Fact]
    public async Task NewStartReturnsTheCommittedReceiptUsingTheExactActorIdentityAndRequestFence()
    {
        var f = new Fixture(); var result = await f.Gateway.AcceptPreparedStartAsync(f.Prepared, default);
        Assert.Equal(f.Receipt, result);
        await f.Actors.Received(1).SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Is<StartSystemAdminBacktestingRunCommand>(c =>
            c.CommandId == f.Prepared.OperationId && c.EntityId == f.Prepared.RunId && c.ExpectedRevision == 0
            && c.RequestSha256 == f.Prepared.RequestSha256 && c.TargetRegistrySha256 == f.Prepared.TargetRegistrySha256
            && c.Subject.EntityId == f.Prepared.RunId.Format()), f.Prepared.RunId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FrozenPredecessorChangeRejectsBeforeAnyStartCommand()
    {
        var f = new Fixture();
        f.Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(null,
                f.Receipt with { Id = new(Guid.NewGuid()), Stage = BacktestingRunStage.Completed }))));
        var stale = f.Prepared with { Predecessor = new(null, "") };
        var error = await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.AcceptPreparedStartAsync(stale, default));
        Assert.Equal(409, error.Status); Assert.Equal("BACKTEST.START.PREDECESSOR_CHANGED", error.Message);
        await f.Actors.DidNotReceive().SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task DuplicateStartReturnsItsOriginalReceiptWhileTheWorkerIsUnavailable()
    {
        var f = new Fixture(); f.Admission.IsQualified = false;
        var prior = f.Receipt with { Stage = BacktestingRunStage.Completed, Revision = 6 };
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(Arg.Any<GetSystemAdminBacktestingOperationQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(prior)));
        Assert.Equal(prior, await f.Gateway.AcceptPreparedStartAsync(f.Prepared, default));
        await f.Actors.DidNotReceive().SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>());
        var conflict = await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.AcceptPreparedStartAsync(f.Prepared with { RequestSha256 = new('f', 64) }, default));
        Assert.Equal(409, conflict.Status);
    }
    [Fact]
    public async Task StopRemainsAvailableWithoutQualifiedOrRunningWorkersAndReturnsStoppingNotStopped()
    {
        var f = new Fixture(); f.Admission.IsQualified = false; var receipt = f.Receipt;
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(receipt)));
        f.Actors.SendAsync<StopSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StopSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>())
            .Returns(_ => { receipt = receipt with { Stage = BacktestingRunStage.Stopping, Revision = 2 }; return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(Guid.NewGuid())); });
        var result = await f.Gateway.StopAsync(f.Prepared.RunId, 1, 1, Guid.NewGuid(), new('a', 64), default);
        Assert.Equal(BacktestingRunStage.Stopping, result.Stage);
        Assert.Equal(result, await f.Gateway.StopAsync(f.Prepared.RunId, 1, 1, Guid.NewGuid(), new('a', 64), default));
        await f.Actors.Received(1).SendAsync<StopSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StopSystemAdminBacktestingRunCommand>(), f.Prepared.RunId, Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task ForeignGenerationRevisionAndWrongReceiptIdentityCannotAuthorizeWork()
    {
        var f = new Fixture();
        Assert.Equal(409, (await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.StopAsync(f.Prepared.RunId, 2, 1, Guid.NewGuid(), new('a', 64), default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.StopAsync(f.Prepared.RunId, 1, 2, Guid.NewGuid(), new('a', 64), default))).Status);
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(f.Receipt with { Id = new(Guid.NewGuid()) })));
        Assert.Equal(503, (await Assert.ThrowsAsync<BacktestingControlFailure>(() => f.Gateway.GetRunAsync(f.Prepared.RunId, default))).Status);
    }
    [Fact]
    public void SurvivingControlCannotBeGivenTheRunBusinessClock()
    {
        var f = new Fixture(); var replay = new ReplayTimeProvider(DateTimeOffset.UtcNow, new(Guid.NewGuid(), 1));
        Assert.Throws<ArgumentException>(() => new BacktestingControlGateway(f.Actors, f.Ready, f.Admission, replay));
    }
}
