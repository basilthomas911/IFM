using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.SystemAdmin.UnitTests;

public sealed class BacktestingRunQueryTests
{
    [Theory]
    [InlineData(BacktestingRunStage.Stopped)]
    [InlineData(BacktestingRunStage.Completed)]
    [InlineData(BacktestingRunStage.Failed)]
    public async Task TerminalCurrentReceiptSurvivesReconnectWithoutInventingAnActiveRun(BacktestingRunStage stage)
    {
        var receipt = new BacktestingRun { Id = new(Guid.NewGuid()), Stage = stage };
        var store = Substitute.For<IBacktestingDbReadContext>();
        store.GetCurrentRunAsync(Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<BacktestingRun?>(receipt));
        var result = await new GetSystemAdminBacktestingStatusQuery().ExecuteAsync(store, CancellationToken.None);
        Assert.True(result.Success); Assert.Null(result.Value!.ActiveRun); Assert.Same(receipt, result.Value.CurrentRun);
        await store.DidNotReceive().GetActiveRunAsync(Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task CurrentActiveReceiptIsReturnedFromOneCommittedPointerLookup()
    {
        var receipt = new BacktestingRun { Id = new(Guid.NewGuid()), Stage = BacktestingRunStage.Replaying };
        var store = Substitute.For<IBacktestingDbReadContext>();
        store.GetCurrentRunAsync(Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<BacktestingRun?>(receipt));
        var result = await new GetSystemAdminBacktestingStatusQuery().ExecuteAsync(store, CancellationToken.None);
        Assert.Same(receipt, result.Value!.ActiveRun); Assert.Same(receipt, result.Value.CurrentRun);
        Assert.Single(store.ReceivedCalls());
    }
    [Fact]
    public async Task IdleStatusIsSuccessfulWithoutInventingAnActiveRun()
    {
        var store = Substitute.For<IBacktestingDbReadContext>();
        store.GetActiveRunAsync(Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<BacktestingRun?>(null));
        var result = await new GetSystemAdminBacktestingStatusQuery().ExecuteAsync(store, CancellationToken.None);
        Assert.True(result.Success);
        Assert.Null(result.Value!.ActiveRun);
    }

    [Fact]
    public async Task QueryReturnsCommittedProjectionWithoutReconstructingCommandState()
    {
        var projected = new BacktestingRun { Id = new(Guid.NewGuid()), Revision = 5, Stage = BacktestingRunStage.Replaying };
        var store = Substitute.For<IBacktestingDbReadContext>();
        store.GetRunAsync(projected.Id, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<BacktestingRun?>(projected));
        var result = await new GetSystemAdminBacktestingRunQuery { EntityId = projected.Id }.ExecuteAsync(store, CancellationToken.None);
        Assert.True(result.Success);
        Assert.Same(projected, result.Value);
        Assert.Single(store.ReceivedCalls());
    }

    [Fact]
    public async Task OperationLookupReturnsOriginalRunReceipt()
    {
        var projected = new BacktestingRun { Id = new(Guid.NewGuid()), OperationId = Guid.NewGuid(), Revision = 4 };
        var store = Substitute.For<IBacktestingDbReadContext>();
        store.GetOperationAsync(projected.OperationId, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<BacktestingRun?>(projected));
        var result = await new GetSystemAdminBacktestingOperationQuery { OperationId = projected.OperationId }.ExecuteAsync(store, CancellationToken.None);
        Assert.True(result.Success);
        Assert.Equal(projected.Id, result.Value!.Id);
    }

    [Fact]
    public async Task InvalidLookupIdentitiesDoNotReachStorage()
    {
        var store = Substitute.For<IBacktestingDbReadContext>();
        Assert.False((await new GetSystemAdminBacktestingRunQuery().ExecuteAsync(store, CancellationToken.None)).Success);
        Assert.False((await new GetSystemAdminBacktestingOperationQuery().ExecuteAsync(store, CancellationToken.None)).Success);
        Assert.Empty(store.ReceivedCalls());
    }

    [Fact]
    public void QueryActorConstructionDoesNotReadOrProcessBusinessWork()
    {
        var store = Substitute.For<IBacktestingDbReadContext>();
        var context = new SystemAdminBacktestingRunQueryContext(Substitute.For<IActorSupervisor>(), store,
            NullLogger<SystemAdminBacktestingRunQueryActor>.Instance);
        _ = new SystemAdminBacktestingRunQueryActor(context);
        Assert.Empty(store.ReceivedCalls());
        Assert.Equal(3, SystemAdminBacktestingRunQueryActor.SupportedQueryTypes.Count);
    }
}
