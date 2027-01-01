using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyTypedAsyncAuditTests
{
    sealed class Scope(Action done) : IDisposable { public void Dispose() => done(); }
    [Fact]
    public async Task Blocked_audit_writer_does_not_delay_next_strategy_evaluation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receipt = new TaskCompletionSource<EsDailyBinaryAuditAppendReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scopeDepth = 0;
        await using var audit = new EsDailyBoundedAuditSink((_, _) => throw new InvalidOperationException("Runtime audit cannot use legacy JSON."),
            new(100, 128L * 1048576, 100, 8L * 1048576, 20, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(25)),
            new(128, 1048576, 100000));
        audit.BindAppendScope(() => { Interlocked.Increment(ref scopeDepth); return new Scope(() => Interlocked.Decrement(ref scopeDepth)); });
        audit.BindBinaryRuntimeAppend(async(rows,token)=>{Assert.Equal(1,Volatile.Read(ref scopeDepth));entered.TrySetResult();await receipt.Task.WaitAsync(token);return new(true,rows.Count,rows.Sum(r=>r.Decisions.Length),rows.Count,rows.Count*2+rows.Sum(r=>r.Decisions.Length),0,0,0);});
        await audit.StartAsync();
        var scope = Guid.NewGuid().ToString("D");
        EsDailySnapshotCaptureTrigger Trigger() => new("Tests", scope, Guid.NewGuid(), "epoch", 1, 1, 1);
        var binding = new EsDailyTypedFinancialBinding((_, _) => throw new InvalidOperationException("SQL reader called"),
            audit, async token => { await audit.DrainAsync(token); return audit.Status; },
            Substitute.For<IEsDailySnapshotPostDecisionHandoff>(), _ => ValueTask.CompletedTask, CancellationToken.None,
            observeRuntime: audit.TryRecordRuntime,
            readCachedAuthority: t => EsDailySnapshotFinancialProjection.Missing(new(t.Namespace, t.EvaluationScopeId, "ES", new(2026, 11, 4)), 1));
        var adapter = new EsDailyTypedFinancialAdapter(new(() => 1), new(128, 1048576, 100000), binding);
        try
        {
            var first = await adapter.EvaluateAsync(Trigger(), new(null, []));
            Assert.Null(first.RecordedGroup);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(receipt.Task.IsCompleted);
            var next = adapter.EvaluateAsync(Trigger(), new(null, []));
            Assert.True(next.IsCompletedSuccessfully);
            var result = await next;
            Assert.Null(result.RecordedGroup);
            Assert.Equal(4, result.Evaluation.Runtime.DecisionCount);
            Assert.False(receipt.Task.IsCompleted);
        }
        finally { receipt.TrySetResult(new(true,0,0,0,0,0,0,0)); }
        await audit.DrainAsync();
        Assert.Equal(0, Volatile.Read(ref scopeDepth));
    }
}
