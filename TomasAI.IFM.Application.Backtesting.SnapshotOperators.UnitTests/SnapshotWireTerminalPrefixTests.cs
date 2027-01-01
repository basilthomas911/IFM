using System.Collections.Concurrent;
using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using static SnapshotAdapterFixture;

public sealed class SnapshotWireTerminalPrefixTests
{
    sealed class Sink : IEsDailySnapshotDecisionSink
    {
        public ConcurrentQueue<EsDailyOperatorResult> Actual { get; } = new();
        public ConcurrentQueue<EsDailyIdentity> Begun { get; } = new();
        public ConcurrentQueue<(EsDailyIdentity Identity, ImmutableArray<EsDailyOperatorResult> Prefix, EsDailySnapshotObserverFailure? Failure)> Terminal { get; } = new();
        public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot, EsDailyOperatorResult result, CancellationToken token)
        { Actual.Enqueue(result); return ValueTask.CompletedTask; }
        public ValueTask BeginWorkflowAsync(EsDailyStrategySnapshot snapshot, CancellationToken token)
        { Begun.Enqueue(snapshot.Identity); return ValueTask.CompletedTask; }
        public ValueTask CompleteWorkflowAsync(EsDailyStrategySnapshot snapshot, ImmutableArray<EsDailyOperatorResult> prefix, CancellationToken token)
        { Terminal.Enqueue((snapshot.Identity, prefix, null)); return ValueTask.CompletedTask; }
        public ValueTask RecordWorkflowFailureAsync(EsDailyStrategySnapshot snapshot, ImmutableArray<EsDailyOperatorResult> prefix, EsDailySnapshotObserverFailure failure, CancellationToken token)
        { Terminal.Enqueue((snapshot.Identity, prefix, failure)); return ValueTask.CompletedTask; }
    }

    static EsDailyStrategySnapshot[] Inputs(Func<EsDailyStrategySnapshot, EsDailyStrategySnapshot>? bull = null,
        bool unknownBear = false) => SnapshotSemanticFixture.Inputs().Select(s =>
    {
        if (s.Identity.StrategyCode == EsDailyStrategyCode.MorningBull)
        {
            s = s with { MorningBull = P(s.MorningBull.Value! with { History = P(s.MorningBull.Value!.History.Value! with
                { Qualified = P(new EsDailyFlag(true)), PriorSessions = N(5, "sessions") }) }) };
            s = bull?.Invoke(s) ?? s;
        }
        else if (unknownBear && s.Identity.StrategyCode == EsDailyStrategyCode.MorningBear)
            s = s with { InstrumentSession = new() };
        else s = s with { Configuration = P(s.Configuration.Value! with { Enabled = P(new EsDailyFlag(false)) }) };
        return s with { SnapshotHash = EsDailySnapshotWire.Hash(s with { SnapshotHash = null }, Limits) };
    }).ToArray();

    sealed class FailedMarket : IEsDailySnapshotMarketPolicy
    {
        public EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot) => throw new InvalidOperationException("Controlled market operator failure.");
    }

    sealed class AfterFault(EsDailyOperator stage) : IEsDailySnapshotWorkflowObserver
    {
        public ConcurrentQueue<(EsDailyStrategyCode Strategy, EsDailyOperator Stage)> Entered { get; } = new();
        public ValueTask BeforeAsync(EsDailyStrategySnapshot snapshot, EsDailyOperator current, CancellationToken token)
        { Entered.Enqueue((snapshot.Identity.StrategyCode, current)); return ValueTask.CompletedTask; }
        public ValueTask AfterAsync(EsDailyStrategySnapshot snapshot, EsDailyOperatorResult result, CancellationToken token)
        {
            if (snapshot.Identity.StrategyCode == EsDailyStrategyCode.MorningBull && result.Operator == stage)
                throw new InvalidOperationException("Controlled After observer failure.");
            return ValueTask.CompletedTask;
        }
    }

    sealed class HandoffCounter : IEsDailySnapshotPostDecisionHandoff
    {
        public int Calls;
        public ValueTask DispatchAsync(EsDailyStrategySnapshot snapshot, ImmutableArray<EsDailyOperatorResult> prefix, CancellationToken token)
        { Interlocked.Increment(ref Calls); return ValueTask.CompletedTask; }
    }

    static async Task<EsDailyOperatorResult[]> Run(EsDailyStrategySnapshot[] facts, IEsDailySnapshotMarketPolicy? market = null,
        IEsDailySnapshotWorkflowObserver? observer = null, HandoffCounter? handoff = null, Action<Sink>? inspect = null)
    {
        var sink = new Sink();
        // A long group deadline makes a missing terminal-participant registration fail this
        // two-second test rather than accidentally succeeding via timeout arbitration.
        using var selection = new EsDailySnapshotSelectionCoordinator(TimeProvider.System,
            _ => DateTimeOffset.UtcNow.AddSeconds(30), Limits, 8, 32);
        long clock = 1;
        var workflow = new EsDailySnapshotWorkflow(sink, () => Interlocked.Increment(ref clock), Limits,
            "Controlled.TerminalPrefix", market ?? new EsDailySnapshotMarketPolicy(), selection,
            new EsDailySnapshotCompositionPolicy(), new EsDailySnapshotRiskPolicy(Limits), handoff, observer);
        var zero = new EsDailyNumber(EsDailyNumericType.Int64, "nanoseconds", "Controlled.TerminalPrefix", ExactText: "0");
        var one = zero with { Unit = "ratio", ExactText = "1" };
        var mapping = new EsDailyClockMapping("Controlled.TerminalPrefix", "1", "Source", "Source", "Controlled.TerminalPrefix", zero, zero, one, one);
        await Task.WhenAll(facts.Select(s => workflow.EvaluateAsync(new(new("EvaluateEsDailyStrategySnapshot"), s,
            s.PriorContext.Value ?? new(), mapping, Guid.NewGuid().ToString("D")), default).AsTask()))
            .WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, workflow.AuditFailureCount);
        Assert.Equal(4, sink.Begun.Count);
        Assert.Equal(4, sink.Terminal.Count);
        var all = sink.Actual.ToArray();
        Assert.DoesNotContain(all, r => r.BusinessDecision == EsDailyBusinessDecision.BlockedByUpstream);
        foreach (var s in facts)
        {
            var prefix = all.Where(r => r.Identity == s.Identity).OrderBy(r => r.Operator).ToArray();
            Assert.InRange(prefix.Length, 1, 5);
            Assert.Equal(Enumerable.Range(1, prefix.Length), prefix.Select(r => (int)r.Operator));
            Assert.All(prefix, r => Assert.Empty(EsDailyContractStructure.ValidateTerminalResult(r, Limits)));
            var terminal = Assert.Single(sink.Terminal, t => t.Identity == s.Identity);
            Assert.Equal(prefix, terminal.Prefix);
        }
        inspect?.Invoke(sink);
        return all;
    }

    [Fact]
    public async Task Terminal_regime_participants_do_not_block_the_sole_eligible_target()
    {
        var all = await Run(Inputs());
        var bull = all.Where(r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBull).OrderBy(r => r.Operator).ToArray();
        Assert.Equal(5, bull.Length);
        Assert.Equal(EsDailyBusinessDecision.RiskApproved, bull[^1].BusinessDecision);
        Assert.All(all.Where(r => r.Identity.StrategyCode != EsDailyStrategyCode.MorningBull),
            r => Assert.Equal(EsDailyOperator.RegimeDiscovery, r.Operator));
        Assert.Equal(8, all.Length);
    }

    [Fact]
    public async Task Market_no_trade_saves_both_actual_decisions_and_returns_without_selection()
    {
        var all = await Run(Inputs(s => s with { Market = P(s.Market.Value! with { FeedHealthy = P(new EsDailyFlag(false)) }) }));
        var bull = all.Where(r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBull).OrderBy(r => r.Operator).ToArray();
        Assert.Equal(2, bull.Length);
        Assert.Equal("MC.FEED_UNHEALTHY", bull[^1].ReasonCode);
        Assert.DoesNotContain(all, r => r.Operator >= EsDailyOperator.TradeSelection);
        Assert.Equal(5, all.Length);
    }

    [Fact]
    public async Task Unknown_terminal_peer_is_registered_without_inventing_a_selection_decision()
    {
        var all = await Run(Inputs(unknownBear: true));
        var bear = Assert.Single(all.Where(r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBear));
        Assert.Equal(EsDailyBusinessDecision.InputUnavailable, bear.BusinessDecision);
        var bull = all.Where(r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBull).OrderBy(r => r.Operator).ToArray();
        Assert.Equal(3, bull.Length);
        Assert.Equal("ES_DAILY.SELECTION_GROUP_UNAVAILABLE", bull[^1].ReasonCode);
    }

    [Fact]
    public async Task Operator_exception_is_the_terminal_actual_decision()
    {
        var all = await Run(Inputs(), new FailedMarket());
        var bull = all.Where(r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBull).OrderBy(r => r.Operator).ToArray();
        Assert.Equal(2, bull.Length);
        Assert.Equal(EsDailyExecutionStatus.Failed, bull[^1].ExecutionStatus);
        Assert.Equal("PIPELINE.TECHNICAL_FAILURE", bull[^1].ReasonCode);
        Assert.Contains("Controlled market operator failure", bull[^1].Explanation);
        Assert.DoesNotContain(all, r => r.Operator >= EsDailyOperator.TradeSelection);
    }

    [Theory]
    [InlineData(EsDailyOperator.RegimeDiscovery)]
    [InlineData(EsDailyOperator.MarketCondition)]
    [InlineData(EsDailyOperator.TradeSelection)]
    [InlineData(EsDailyOperator.OrderComposition)]
    [InlineData(EsDailyOperator.RiskManagement)]
    public async Task After_observer_failure_preserves_positive_prefix_and_records_one_workflow_error(EsDailyOperator failedStage)
    {
        var fault = new AfterFault(failedStage); var handoff = new HandoffCounter();
        var all = await Run(Inputs(), observer: fault, handoff: handoff, inspect: sink =>
        {
            var terminal = Assert.Single(sink.Terminal, t => t.Identity.StrategyCode == EsDailyStrategyCode.MorningBull);
            Assert.NotNull(terminal.Failure);
            Assert.Equal(failedStage, terminal.Failure.Operator);
            Assert.Equal("After", terminal.Failure.Boundary);
            Assert.Equal(nameof(InvalidOperationException), terminal.Failure.Category);
            Assert.Contains("Controlled After observer failure", terminal.Failure.Explanation);
            Assert.Equal((int)failedStage, terminal.Prefix.Length);
            Assert.All(terminal.Prefix, r => Assert.True(EsDailyProcessedDecisionSequence.Positive(r.Operator, r.ExecutionStatus, r.BusinessDecision)));
        });
        Assert.Equal(0, handoff.Calls);
        Assert.DoesNotContain(all, r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBull && r.Operator > failedStage);
        Assert.Equal(Enumerable.Range(1, (int)failedStage), fault.Entered.Where(x => x.Strategy == EsDailyStrategyCode.MorningBull).Select(x => (int)x.Stage));
    }

    [Fact]
    public async Task After_no_trade_failure_is_a_separate_error_not_a_rewritten_operator()
    {
        var facts = Inputs(s => s with { MorningBull = P(s.MorningBull.Value! with
            { Wave = P(s.MorningBull.Value!.Wave.Value! with { Direction = P("Down") }) }) });
        var actual = await Run(facts, observer: new AfterFault(EsDailyOperator.RegimeDiscovery), inspect: sink =>
        {
            var terminal = Assert.Single(sink.Terminal, t => t.Identity.StrategyCode == EsDailyStrategyCode.MorningBull);
            Assert.NotNull(terminal.Failure);
            var original = Assert.Single(terminal.Prefix);
            Assert.Equal(EsDailyBusinessDecision.NotEligible, original.BusinessDecision);
            Assert.Equal("RD.WAVE_DIRECTION", original.ReasonCode);
        });
        Assert.Single(actual, r => r.Identity.StrategyCode == EsDailyStrategyCode.MorningBull);
    }
}
