using System.Collections.Immutable;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyTypedApplicationAdapterTests
{
    static EsDailySnapshotCaptureTrigger Trigger() => new("UnitTests", Guid.NewGuid().ToString("D"), Guid.NewGuid(), "epoch", 1, 1, 1);
    static EsDailyTypedSnapshotInputs Missing() => new(null, []);
    static EsDailyCanonicalLimits Limits() => new(128, 1048576, 100000);
    static EsDailyAuditSinkStatus Drained() => new(Accepting: true, RetainedItems: 0, RetainedBytes: 0,
        RetainedEvaluations: 0, TrackingBytes: 0, Dropped: 0, AppendUnconfirmed: 0, DeliveryUnconfirmed: 0,
        Committed: 0, Finalized: 0, UnjoinedAppends: 0, Diagnostics: []);

    sealed class SourceAudit : IEsDailyRuntimeSourceAudit
    {
        public string ExtensionKey => "Unit.SourceAudit";
        public EsDailyCanonicalValue MaterializeValue() => throw new InvalidOperationException("Export must not occur during typed evaluation.");
    }

    [Fact]
    public void Loaded_preparation_is_reused_and_milestone_audit_stays_typed_in_hot_scope()
    {
        var trigger = Trigger();
        var prepared = new EsDailyRuntimePreparedContext(Enum.GetValues<EsDailyStrategyCode>()
            .Select(s => EsDailyRuntimeCaptureOwner.MissingFacts(trigger, s, "Fixture")));
        var policies = new EsDailyRuntimePreparedPolicies(prepared);
        var session = new EsDailyTypedWorkflowSession(prepared, policies, () => 1);
        var audit = new SourceAudit();
        EsDailyTypedEvaluation result;
        var before = EsDailyRuntimeHotPathScope.ForbiddenCalls;
        using (EsDailyRuntimeHotPathScope.Enter()) result = session.Evaluate(trigger, Missing(), sourceAudit: audit);
        Assert.Same(prepared, result.Runtime.Group.Prepared);
        Assert.Same(audit, result.Runtime.Group.SourceAudit);
        Assert.Equal(before, EsDailyRuntimeHotPathScope.ForbiddenCalls);
    }

    [Fact]
    public async Task Default_profile_evaluates_all_five_decisions_without_wire_hash_or_financial_executor()
    {
        var session = new EsDailyTypedWorkflowSession(() => 1);
        var adapter = new EsDailyTypedFinancialAdapter(session, Limits());
        var before = EsDailyRuntimeHotPathScope.ForbiddenCalls;
        var result = await adapter.EvaluateAsync(Trigger(), Missing());
        Assert.False(result.FinancialExecutionEnabled);
        Assert.Null(result.RecordedGroup);
        Assert.False(adapter.RequiresFinancialJoin);
        Assert.Equal(4, result.Evaluation.Runtime.SnapshotCount);
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
        Assert.All(result.Evaluation.Runtime.Group.Snapshots, snapshot =>
        {
            Assert.Null(snapshot.Facts.SnapshotHash);
            Assert.Equal(5, result.Evaluation.Runtime.Decisions.Count(d => ReferenceEquals(d.Snapshot, snapshot)));
        });
        Assert.Equal(before, EsDailyRuntimeHotPathScope.ForbiddenCalls);
        Assert.Equal(1, session.EvaluationCount);
    }

    [Fact]
    public async Task Completion_blocks_another_evaluation_and_fresh_run_has_its_own_prepared_owner()
    {
        var first = new EsDailyTypedFinancialAdapter(new(() => 1), Limits());
        var a = await first.EvaluateAsync(Trigger(), Missing());
        await first.CompleteAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => first.EvaluateAsync(Trigger(), Missing()).AsTask());
        var second = new EsDailyTypedFinancialAdapter(new(() => 1), Limits());
        var b = await second.EvaluateAsync(Trigger(), Missing());
        Assert.NotSame(a.Evaluation.Runtime.Group.Prepared, b.Evaluation.Runtime.Group.Prepared);
        Assert.NotEqual(a.Evaluation.Runtime.Group.GroupId, b.Evaluation.Runtime.Group.GroupId);
    }

    [Fact]
    public async Task Cancelled_admission_performs_no_evaluation()
    {
        var session = new EsDailyTypedWorkflowSession(() => 1);
        var adapter = new EsDailyTypedFinancialAdapter(session, Limits());
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.EvaluateAsync(Trigger(), Missing(), stop.Token).AsTask());
        Assert.Equal(0, session.EvaluationCount);
    }

    [Fact]
    public void Actual_authority_replaces_supplied_authority_without_mutating_prepared_source()
    {
        var trigger = Trigger();
        var key = EsDailyCapturedRiskAuthorityCodec.ExtensionKey;
        var facts = Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(strategy => strategy, strategy =>
            EsDailyRuntimeCaptureOwner.MissingFacts(trigger, strategy, "Fixture") with
            { Extensions = ImmutableDictionary<string, EsDailyCanonicalValue>.Empty.Add(key, new EsDailyCanonicalValue.String("supplied")) });
        var source = new EsDailySnapshotSourceView("epoch", 1, 1, facts);
        var request = new EsDailyFinancialPublicationRequest(trigger.Namespace, trigger.EvaluationScopeId, "ES", new(2026, 11, 4));
        var supplied = EsDailySnapshotFinancialProjection.Missing(request, 1) with
        {
            Targets = facts.ToImmutableDictionary(p => p.Key, p => new EsDailySnapshotAuxiliaryTarget { Extensions = p.Value.Extensions })
        };
        var actual = EsDailySnapshotFinancialProjection.Missing(request, 1);
        var result = EsDailyTypedSnapshotInputs.WithActualFinancialAuthority(trigger, source, [supplied], [], actual);
        Assert.Same(actual, result.Publications[^1]);
        Assert.All(result.Source!.Targets.Values, value => Assert.False(value.Extensions.ContainsKey(key)));
        Assert.All(result.Publications.Take(result.Publications.Count - 1).SelectMany(p => p.Targets.Values), value => Assert.False(value.Extensions.ContainsKey(key)));
        Assert.All(source.Targets.Values, value => Assert.True(value.Extensions.ContainsKey(key)));
        Assert.All(supplied.Targets.Values, value => Assert.True(value.Extensions.ContainsKey(key)));
    }

    [Fact]
    public async Task Unconfirmed_audit_preserves_twenty_decisions_and_blocks_handoff()
    {
        var session = new EsDailyTypedWorkflowSession(() => 1);
        var authorityReads = 0;
        var handoff = Substitute.For<IEsDailySnapshotPostDecisionHandoff>();
        var binding = new EsDailyTypedFinancialBinding((trigger, token) =>
        {
            authorityReads++;
            return ValueTask.FromResult(EsDailySnapshotFinancialProjection.Missing(
                new(trigger.Namespace, trigger.EvaluationScopeId, "ES", new(2026, 11, 4)), 1));
        }, Substitute.For<IEsDailySnapshotDecisionSink>(), _ => Task.FromResult(Drained() with { AppendUnconfirmed = 1 }),
            handoff, _ => ValueTask.CompletedTask, CancellationToken.None);
        var adapter = new EsDailyTypedFinancialAdapter(session, Limits(), binding);
        var result = await adapter.EvaluateAsync(Trigger(), Missing());
        Assert.Equal(1, authorityReads);
        Assert.Equal(1, session.EvaluationCount);
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
        Assert.Equal(EsDailyTypedRecordingState.Failed, result.RecordingState);
        Assert.NotNull(result.RecordingFailure);
        Assert.False(adapter.RequiresFinancialJoin);
        await handoff.DidNotReceive().DispatchAsync(Arg.Any<EsDailyStrategySnapshot>(), Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Concurrent_admission_has_no_waiting_entry_queue()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<EsDailyAuditSinkStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var binding = new EsDailyTypedFinancialBinding((trigger, token) => throw new OperationCanceledException(),
            Substitute.For<IEsDailySnapshotDecisionSink>(), _ => { entered.SetResult(); return release.Task; },
            Substitute.For<IEsDailySnapshotPostDecisionHandoff>(), _ => ValueTask.CompletedTask, CancellationToken.None);
        var adapter = new EsDailyTypedFinancialAdapter(new(() => 1), Limits(), binding);
        var first = adapter.EvaluateAsync(Trigger(), Missing()).AsTask();
        await entered.Task;
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.EvaluateAsync(Trigger(), Missing()).AsTask());
        release.SetResult(Drained());
        var result = await first;
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
        Assert.NotNull(result.FinancialInputFailure);
    }

    [Fact]
    public async Task Failed_authority_read_still_evaluates_without_reusing_supplied_authority()
    {
        var handoff = Substitute.For<IEsDailySnapshotPostDecisionHandoff>();
        var binding = new EsDailyTypedFinancialBinding((trigger, token) => throw new IOException("Unavailable"),
            Substitute.For<IEsDailySnapshotDecisionSink>(), _ => Task.FromResult(Drained()),
            handoff, _ => ValueTask.CompletedTask, CancellationToken.None);
        var adapter = new EsDailyTypedFinancialAdapter(new(() => 1), Limits(), binding);
        var result = await adapter.EvaluateAsync(Trigger(), Missing());
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
        Assert.NotNull(result.FinancialInputFailure);
        Assert.All(result.Evaluation.Runtime.Group.Snapshots,
            s => Assert.False(s.Facts.Extensions.ContainsKey(EsDailyCapturedRiskAuthorityCodec.ExtensionKey)));
        await handoff.DidNotReceive().DispatchAsync(Arg.Any<EsDailyStrategySnapshot>(), Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Material_handoff_uses_owner_lifetime_and_failed_join_retains_obligation()
    {
        using var ui = new CancellationTokenSource();
        using var owner = new CancellationTokenSource();
        var joins = 0;
        var handoff = Substitute.For<IEsDailySnapshotPostDecisionHandoff>();
        handoff.DispatchAsync(Arg.Any<EsDailyStrategySnapshot>(), Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                ui.Cancel();
                Assert.Equal(owner.Token, call.Arg<CancellationToken>());
                Assert.False(call.Arg<CancellationToken>().IsCancellationRequested);
                return ValueTask.FromException(new IOException("Unknown handoff reply"));
            });
        var binding = new EsDailyTypedFinancialBinding((trigger, token) => throw new NotSupportedException(),
            Substitute.For<IEsDailySnapshotDecisionSink>(), _ => Task.FromResult(Drained()), handoff,
            token => { Assert.Equal(owner.Token, token); joins++; return joins == 1 ? ValueTask.FromException(new IOException("Retain owner")) : ValueTask.CompletedTask; }, owner.Token);
        var snapshot = EsDailyRuntimeCaptureOwner.MissingFacts(Trigger(), EsDailyStrategyCode.MorningBull, "Boundary fixture; no financial execution");
        await Assert.ThrowsAsync<IOException>(() => binding.DispatchAsync(snapshot, [], ui.Token).AsTask());
        Assert.True(binding.RequiresFinancialJoin);
        await Assert.ThrowsAsync<IOException>(() => binding.JoinAsync().AsTask());
        Assert.True(binding.RequiresFinancialJoin);
        await binding.JoinAsync();
        Assert.False(binding.RequiresFinancialJoin);
        Assert.Equal(2, joins);
        await handoff.Received(1).DispatchAsync(snapshot, Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), owner.Token);
    }

    [Fact]
    public async Task Cancellation_before_material_handoff_calls_no_owner()
    {
        var handoff = Substitute.For<IEsDailySnapshotPostDecisionHandoff>();
        var binding = new EsDailyTypedFinancialBinding((trigger, token) => throw new NotSupportedException(),
            Substitute.For<IEsDailySnapshotDecisionSink>(), _ => Task.FromResult(Drained()), handoff,
            _ => ValueTask.CompletedTask, CancellationToken.None);
        using var stop = new CancellationTokenSource(); stop.Cancel();
        var snapshot = EsDailyRuntimeCaptureOwner.MissingFacts(Trigger(), EsDailyStrategyCode.MorningBull, "Boundary fixture");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => binding.DispatchAsync(snapshot, [], stop.Token).AsTask());
        Assert.False(binding.RequiresFinancialJoin);
        await handoff.DidNotReceive().DispatchAsync(Arg.Any<EsDailyStrategySnapshot>(), Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Already_allocated_material_owner_is_joined_even_without_a_strategy_handoff()
    {
        var joins = 0;
        var handoff = Substitute.For<IEsDailySnapshotPostDecisionHandoff>();
        var binding = new EsDailyTypedFinancialBinding((trigger, token) => throw new NotSupportedException(),
            Substitute.For<IEsDailySnapshotDecisionSink>(), _ => Task.FromResult(Drained()), handoff,
            _ => { joins++; return ValueTask.CompletedTask; }, CancellationToken.None, initiallyRequiresFinancialJoin: true);
        var adapter = new EsDailyTypedFinancialAdapter(new(() => 1), Limits(), binding);
        Assert.True(adapter.RequiresFinancialJoin);
        await adapter.CompleteAsync();
        Assert.Equal(1, joins);
        Assert.False(adapter.RequiresFinancialJoin);
        await handoff.DidNotReceive().DispatchAsync(Arg.Any<EsDailyStrategySnapshot>(), Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), Arg.Any<CancellationToken>());
    }
}
