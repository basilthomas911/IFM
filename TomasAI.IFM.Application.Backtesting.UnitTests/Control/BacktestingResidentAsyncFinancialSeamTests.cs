using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Async source/lifetime component doubles only. No financial binding, broker, journal ACK or financial outcome is fabricated.</summary>
public sealed class BacktestingResidentAsyncFinancialSeamTests
{
    static BacktestingPreparedResidentContext Prepared()
    {
        const string path = @"D:\IFM\Backtesting\BS04-InMemoryRun-v1\qualified-input-import-v1\output-v1";
        var config = JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(Path.Combine(path, "configuration.json")))!;
        var payload = JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(Path.Combine(path, "prepared-session.json")))!;
        return new(Guid.NewGuid(), config.Definition.ProfileId, config.Definition.Revision, payload.SessionDate,
            config.Sessions.Single().PayloadSha256, payload, 1, config.Definition);
    }
    sealed class Results : IBacktestingRuntimeResultSink
    {
        public readonly List<BacktestingResidentRuntimeBatch> Batches = [];
        public void Publish(BacktestingResidentResultBatch batch) => throw new InvalidOperationException("Typed results expected.");
        public void PublishRuntime(BacktestingResidentRuntimeBatch batch) => Batches.Add(batch);
    }
    static BacktestingResidentRunContext Run(BacktestingPreparedResidentContext prepared, Results results) =>
        new(Guid.NewGuid(), 1, prepared.PreparedSessionId, prepared.Revision, ["MorningBull"],
            new(Guid.NewGuid(), prepared.SessionDate, prepared.SessionDate, 50000, new('a', 64), new('b', 64))) { Results = results };
    static string[] Decisions(Results results) => results.Batches.SelectMany(b => b.Result.Decisions)
        .Select(d => $"{d.Snapshot.Strategy}|{d.Operator}|{d.ExecutionStatus}|{d.BusinessDecision}|{d.ReasonCode}").ToArray();

    [Fact]
    public void Disabled_factory_does_not_construct_a_normal_graph_or_select_a_financial_runner()
    {
        var calls = 0;
        var factory = new BacktestingResidentFinancialScopeFactory(createNormalGraph: (prepared, run, setup, token) =>
        { calls++; throw new InvalidOperationException("No graph must be constructed."); });
        Assert.IsType<BacktestingTypedPreparedWorkflowRunner>(factory.Create(Prepared()));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Awaited_source_hooks_preserve_actual_typed_decisions_without_cross_thread_hot_scopes()
    {
        var prepared = Prepared(); var runner = new BacktestingTypedPreparedWorkflowRunner(prepared);
        var plain = new Results(); var plainOutcome = await runner.RunAsync(Run(prepared, plain), default);
        var awaited = new Results(); var source = new PureAsyncSource(runner);
        var outcome = await runner.RunFinancialAsync(Run(prepared, awaited), source, default);
        Assert.NotEmpty(plain.Batches);
        Assert.Equal(Decisions(plain), Decisions(awaited));
        Assert.Equal(plainOutcome.Outcome, outcome.Outcome);
        Assert.Equal(awaited.Batches.Count, source.Evaluations);
        Assert.Equal(source.Before, source.After);
    }

    [Fact]
    public async Task Ui_stop_suppresses_new_strategy_groups_but_continues_required_source_observations()
    {
        var prepared = Prepared(); var runner = new BacktestingTypedPreparedWorkflowRunner(prepared);
        using var ui = new CancellationTokenSource();
        var source = new PureAsyncSource(runner, ui); var results = new Results();
        var outcome = await runner.RunFinancialAsync(Run(prepared, results), source, ui.Token);
        Assert.True(ui.IsCancellationRequested);
        Assert.True(outcome.IsPartial);
        Assert.Equal(1, source.Evaluations);
        Assert.True(source.AfterCancellation >= 2);
        Assert.False(source.RequiresSourceContinuation);
    }

    sealed class PureAsyncSource : IBacktestingResidentFinancialReplay
    {
        readonly EsDailyTypedWorkflowSession calculation;
        readonly CancellationTokenSource? stopUi;
        public PureAsyncSource(BacktestingTypedPreparedWorkflowRunner runner, CancellationTokenSource? stopUi = null)
        { calculation = runner.CreateFinancialSession(() => checked((DateTimeOffset.UtcNow.UtcTicks - DateTime.UnixEpoch.Ticks) * 100), "PhysicalUtc"); this.stopUi = stopUi; }
        public string SnapshotNamespace => "ResidentPrepared";
        public string EvaluationScope => "AsyncComponent";
        public long KnowledgeCutNs { get; private set; }
        public CancellationToken MaterialLifetime => CancellationToken.None;
        public bool RequiresSourceContinuation => stopUi?.IsCancellationRequested == true && AfterCancellation < 3;
        public int Before, After, AfterCancellation, Evaluations;
        public EsDailyTypedOriginCapture BindOrigin(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedPreparedSourceCoordinate raw)
            => new(trigger, null, null, null); // Pure calculation equivalence double; never an actual financial binding.
        public async ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token)
        { await Task.Yield(); token.ThrowIfCancellationRequested(); Assert.False(EsDailyRuntimeHotPathScope.IsActive); KnowledgeCutNs = row.AvailableNs; Before++; }
        public async ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate source, CancellationToken token)
        { await Task.Yield(); token.ThrowIfCancellationRequested(); Assert.False(EsDailyRuntimeHotPathScope.IsActive); }
        public async ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token)
        { await Task.Yield(); token.ThrowIfCancellationRequested(); Assert.False(EsDailyRuntimeHotPathScope.IsActive); After++; if (stopUi?.IsCancellationRequested == true) AfterCancellation++; }
        public ValueTask<EsDailyTypedApplicationResult> EvaluateAsync(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedSnapshotInputs inputs,
            CancellationToken token, IEsDailyRuntimeSourceAudit? sourceAudit)
        {
            var actual = calculation.Evaluate(trigger, inputs, token, sourceAudit);
            Evaluations++; stopUi?.Cancel();
            return ValueTask.FromResult(new EsDailyTypedApplicationResult(actual, null, false));
        }
    }
}
