using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyAsyncHandoffTests
{
    static EsDailyRuntimeGroupResult Group() => new EsDailyTypedWorkflowSession(() => 1).Evaluate(
        new EsDailySnapshotCaptureTrigger("Tests", Guid.NewGuid().ToString("D"), Guid.NewGuid(), "epoch", 1, 1, 1), new(null, [])).Runtime;

    [Fact]
    public async Task Enqueue_returns_before_material_work_and_blocks_second_wave_until_owner_takes_over()
    {
        using var ui = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        string? blocked = null;
        var owner = new EsDailyTypedAsyncHandoff(async (_, token) =>
        {
            Interlocked.Increment(ref calls); entered.SetResult();
            await release.Task;
            Assert.False(token.IsCancellationRequested);
            blocked = "PositionAlreadyOpen"; // Fake receipt owner; no broker/order/accounting is executed.
        }, () => blocked, CancellationToken.None);
        Assert.Equal("Pending", owner.TrySubmit(Group(), ui.Token).Phase);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(owner.IsPending);
        Assert.Equal("TradeSubmissionPending", owner.TrySubmit(Group(), CancellationToken.None).Reason);
        ui.Cancel(); release.SetResult();
        await owner.JoinAdmissionAsync(CancellationToken.None);
        Assert.Equal("PositionAlreadyOpen", owner.TrySubmit(Group(), CancellationToken.None).Reason);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Unknown_material_reply_keeps_entries_fenced_under_original_group()
    {
        var group = Group();
        var owner = new EsDailyTypedAsyncHandoff((_, _) => ValueTask.FromException(new IOException("Unknown receipt")),
            () => null, CancellationToken.None);
        Assert.Equal("Pending", owner.TrySubmit(group, CancellationToken.None).Phase);
        await Assert.ThrowsAsync<IOException>(() => owner.JoinAdmissionAsync(CancellationToken.None));
        Assert.Equal(group.Group.GroupId, owner.State.GroupId);
        Assert.Equal("Unknown", owner.State.Phase);
        Assert.Equal("FinancialOutcomeUnknown", owner.TrySubmit(Group(), CancellationToken.None).Reason);
    }

    [Fact]
    public void Open_position_refusal_does_not_start_worker()
    {
        var calls = 0;
        var owner = new EsDailyTypedAsyncHandoff((_, _) => { calls++; return ValueTask.CompletedTask; },
            () => "PositionAlreadyOpen", CancellationToken.None);
        Assert.Equal("PositionAlreadyOpen", owner.TrySubmit(Group(), CancellationToken.None).Reason);
        Assert.False(owner.IsPending);
        Assert.Equal(0, calls);
    }
}
