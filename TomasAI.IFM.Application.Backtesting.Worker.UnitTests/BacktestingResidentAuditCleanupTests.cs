using System.Reflection;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingResidentAuditCleanupTests
{
    [Fact]
    public async Task Unjoined_audit_retains_original_graph_and_run_binding()
    {
        // Only the teardown boundary is constructed; no financial execution or IO.
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new EsDailyBoundedAuditSink((_, _) => throw new NotSupportedException(),
            new(1, 65536, 1, 65536, 8, TimeSpan.FromMilliseconds(5),
                TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(40)), new(8, 1024, 32));
        Set(sink, "worker", Task.CompletedTask); Set(sink, "activeAppend", pending.Task);
        var resources = (EsDailyNormalFinancialResources)RuntimeHelpers.GetUninitializedObject(typeof(EsDailyNormalFinancialResources));
        Set(resources, "<Audit>k__BackingField", sink);
        var financial = (EsDailyTypedNormalFinancialComposition)RuntimeHelpers.GetUninitializedObject(typeof(EsDailyTypedNormalFinancialComposition));
        Set(financial, "resources", resources);
        var graph = new Graph();
        var scope = (BacktestingResidentFinancialScope)RuntimeHelpers.GetUninitializedObject(typeof(BacktestingResidentFinancialScope));
        Set(scope, "financial", financial); Set(scope, "graph", graph);
        try
        {
            var task = (Task)typeof(BacktestingResidentFinancialScope)
                .GetMethod("FinishAuditAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scope, null)!;
            await Assert.ThrowsAsync<InvalidOperationException>(() => task);
            Assert.Equal(0, graph.Disposals); Assert.Equal(1, graph.ContextEntries); Assert.Equal(1, graph.ContextExits);
            Assert.StartsWith("BACKTEST.AUDIT.JOIN_FAILED:", (string)typeof(BacktestingResidentFinancialScope)
                .GetField("auditFailure", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scope)!);
        }
        finally { pending.SetResult(); await sink.DisposeAsync(); }
    }
    static void Set(object value, string field, object replacement)
        => value.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(value, replacement);
    sealed class Graph : IAsyncDisposable, IBacktestingResidentOwnedRunContext
    {
        public int Disposals, ContextEntries, ContextExits;
        public IDisposable EnterRunContext() { ContextEntries++; return new Scope(this); }
        public ValueTask DisposeAsync() { Disposals++; return ValueTask.CompletedTask; }
        sealed class Scope(Graph owner) : IDisposable { public void Dispose() => owner.ContextExits++; }
    }
}
