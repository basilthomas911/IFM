using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyResidentAuditCapacityTests
{
    [Theory]
    [InlineData(1048576)]
    [InlineData(524288)]
    public async Task Full_morning_typed_references_fit_fixed_budget_without_waiting_for_writer(int snapshotBytes)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<EsDailyBinaryAuditAppendReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var sink = new EsDailyBoundedAuditSink((_, _) =>
        {
            throw new InvalidOperationException("Runtime audit cannot use legacy JSON.");
        }, new(4096, 512L * 1048576, 4096, 128L * 1048576, 32,
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(35)),
            new(128, snapshotBytes, 100000));
        sink.BindBinaryRuntimeAppend(async(rows,token)=>{entered.TrySetResult();await release.Task.WaitAsync(token);return new(true,rows.Count,rows.Sum(r=>r.Decisions.Length),rows.Count,rows.Count*2+rows.Sum(r=>r.Decisions.Length),0,0,0);});
        await sink.StartAsync();
        var workflow = new EsDailyTypedWorkflowSession(() => 1);
        var scope = Guid.NewGuid().ToString("D");
        EsDailyRuntimeGroupResult Next() => workflow.Evaluate(
            new EsDailySnapshotCaptureTrigger("Tests", scope, Guid.NewGuid(), "epoch", 1, 1, 1),
            new(null, [])).Runtime;
        var accepted = 0;
        try
        {
            Assert.True(sink.TryRecordRuntime(Next()));
            accepted++;
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            for (var i = 1; i < 303; i++)
                if (sink.TryRecordRuntime(Next())) accepted++;
            Assert.False(release.Task.IsCompleted);
            Assert.Equal(303, accepted);
            Assert.Equal(0, sink.Status.Dropped);
            Assert.InRange(sink.Status.RetainedBytes, 1, 512L * 1048576);
        }
        finally { release.TrySetResult(new(true,0,0,0,0,0,0,0)); }
        await sink.DrainAsync();
        Assert.Equal(accepted * 4, sink.Status.Finalized);
        Assert.Equal(0, sink.Status.AppendUnconfirmed);
        Assert.Equal(0, sink.Status.DeliveryUnconfirmed);
    }

    [Fact]
    public async Task Typed_queue_still_rejects_when_declared_reference_budget_is_exhausted()
    {
        var release = new TaskCompletionSource<EsDailyBinaryAuditAppendReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new EsDailyTypedWorkflowSession(() => 1);
        var scope = Guid.NewGuid().ToString("D");
        var group = workflow.Evaluate(new EsDailySnapshotCaptureTrigger("Tests", scope, Guid.NewGuid(), "epoch", 1, 1, 1),new(null, [])).Runtime;
        const int ceiling = 1048576;
        var maximum = 32L * 1048576 + 16L * ceiling + 4096 + 8L * ceiling + group.ReservedBytes + 8192;
        await using var sink = new EsDailyBoundedAuditSink((_, _) => throw new InvalidOperationException("Runtime audit cannot use legacy JSON."),
            new(4096,maximum,4096,8L*ceiling,32,TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(35)),new(128,ceiling,100000));
        sink.BindBinaryRuntimeAppend(async(rows,token)=>{await release.Task.WaitAsync(token);return new(true,rows.Count,rows.Sum(r=>r.Decisions.Length),rows.Count,rows.Count*2+rows.Sum(r=>r.Decisions.Length),0,0,0);});
        await sink.StartAsync();
        try { Assert.True(sink.TryRecordRuntime(group)); Assert.False(sink.TryRecordRuntime(group)); Assert.Equal(1,sink.Status.Dropped); }
        finally { release.TrySetResult(new(true,0,0,0,0,0,0,0)); }
        await sink.DrainAsync();
    }
}
