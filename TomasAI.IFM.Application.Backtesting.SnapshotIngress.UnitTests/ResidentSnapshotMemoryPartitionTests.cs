using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Shared memory partition/retirement checks only; no preparation, market feed,
/// strategy eligibility, broker or financial lifecycle is executed.</summary>
public sealed class ResidentSnapshotMemoryPartitionTests
{
    const string Contract = "ES20261218";
    static readonly DateOnly Date = new(2026, 11, 4);
    static EsDailyAuthorizedSnapshotProjection Projection(string tag, long at = 10, bool history = false)
    {
        var targets = ImmutableDictionary<EsDailyStrategyCode, EsDailySnapshotAuxiliaryTarget>.Empty.Add(
            EsDailyStrategyCode.MorningBull, new() { Configuration = EsDailyField<EsDailyResolvedConfiguration>.Missing(tag) });
        var prepared = history ? new EsDailyPreparedHistoryPublication(new("fixture", Contract, Date, tag, "lineage", "calculator", "fence", "reference"),
            tag + "-history", [], [], [new(EsDailyStrategyCode.MorningBull, "Ready", new EsDailyGuardCutoffs(1, 2, 3, 4, 5),
                new(true, 1, 1, 0, 0, [], 1, true), "component")], at, 0,
            GuardSourceHash: tag + "-guard", H2SourceHash: tag + "-h2", GuardSessionsComplete: true) : null;
        return new(Contract, Date, tag, at, EsDailyField<EsDailyResolvedConfiguration>.Missing(tag), prepared, tag, WorkflowTargets: targets);
    }
    static EsDailyFinancialPublicationRequest Request(string scope) => new("fixture", scope, Contract, Date);
    static EsDailySnapshotAuxiliaryPublication Financial(EsDailyFinancialPublicationRequest request, long at = 10)
        => new(request.Namespace, request.Scope, request.Contract, request.Session.ToString("yyyy-MM-dd"), request.Scope, at, 0,
            ImmutableDictionary<EsDailyStrategyCode, EsDailySnapshotAuxiliaryTarget>.Empty);

    [Fact]
    public void Same_contract_date_has_independent_run_targets_and_no_default_fallback()
    {
        var memory = new EsDailySnapshotPreparationMemory(); var r1 = Guid.NewGuid(); var r2 = Guid.NewGuid();
        var ordinary = Projection("ordinary"); var first = Projection("first"); var second = Projection("second");
        memory.Schedule(Contract, Date); memory.Publish(ordinary);
        using (FinancialDecisionStateScope.Enter(r1))
        {
            Assert.Null(memory.Read(Contract, Date, 100));
            memory.Schedule(Contract, Date); memory.Publish(first);
            Assert.Same(first, memory.Read(Contract, Date, 100));
        }
        using (FinancialDecisionStateScope.Enter(r2))
        {
            Assert.Null(memory.Read(Contract, Date, 100)); Assert.Empty(memory.Requests());
            memory.Schedule(Contract, Date); memory.Publish(second);
            Assert.Same(second, memory.Read(Contract, Date, 100));
            Assert.Equal("second", memory.ReadRetained(Contract, Date, 100).Single().WorkflowTargets![EsDailyStrategyCode.MorningBull].Configuration!.Reason);
        }
        memory.RetireRun(r1);
        using (FinancialDecisionStateScope.Enter(r1))
        { Assert.Null(memory.Read(Contract, Date, 100)); Assert.Empty(memory.ReadRetained(Contract, Date, 100)); Assert.Empty(memory.Requests()); }
        using (FinancialDecisionStateScope.Enter(r2))
        { Assert.Same(second, memory.Read(Contract, Date, 100)); Assert.Single(memory.Requests()); }
        Assert.Same(ordinary, memory.Read(Contract, Date, 100)); Assert.Single(memory.Requests());
    }

    [Fact]
    public void Staged_history_and_frozen_guard_h2_identities_belong_to_the_run_and_retire_together()
    {
        var memory = new EsDailySnapshotPreparationMemory(); var first = Guid.NewGuid(); var second = Guid.NewGuid();
        using (FinancialDecisionStateScope.Enter(first))
        {
            var applied = Projection("first", history: true); memory.Publish(applied);
            var corrected = Projection("first-correction", 20, history: true); memory.Publish(corrected);
            Assert.Same(corrected, memory.ReadStaged(Contract, Date));
            Assert.NotNull(memory.Read(Contract, Date, 100)!.Correction);
        }
        using (FinancialDecisionStateScope.Enter(second))
        {
            Assert.Null(memory.ReadStaged(Contract, Date));
            memory.Publish(Projection("second", history: true));
            var own = memory.Read(Contract, Date, 100)!;
            Assert.Null(own.Correction); Assert.Equal("second-guard", own.AppliedGuardHistory!.GuardSourceHash);
            Assert.Equal("second-h2", own.AppliedH2History!.H2SourceHash);
        }
        memory.RetireRun(first);
        using (FinancialDecisionStateScope.Enter(first))
        {
            Assert.Null(memory.ReadStaged(Contract, Date));
            // Cache cleanup alone does not authorize reusing a retired runtime identity.
            // This explicit component scope verifies all frozen family maps were removed.
            memory.Publish(Projection("fresh-after-cleanup", history: true));
            var own = memory.Read(Contract, Date, 100)!;
            Assert.Null(own.Correction); Assert.Equal("fresh-after-cleanup-guard", own.AppliedGuardHistory!.GuardSourceHash);
        }
        using (FinancialDecisionStateScope.Enter(second)) Assert.Equal("second", memory.Read(Contract, Date, 100)!.AuthorityHash);
    }

    [Fact]
    public void Preparation_retirement_reclaims_the_existing_bounded_capacity_without_resetting_default()
    {
        var memory = new EsDailySnapshotPreparationMemory(); memory.Schedule(Contract, Date); memory.Publish(Projection("ordinary"));
        var runs = Enumerable.Range(0, 63).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var run in runs) using (FinancialDecisionStateScope.Enter(run)) { memory.Schedule(Contract, Date); memory.Publish(Projection(run.ToString())); }
        memory.RetireRun(runs[0]);
        using (FinancialDecisionStateScope.Enter(Guid.NewGuid()))
        { memory.Schedule(Contract, Date); memory.Publish(Projection("replacement")); Assert.Single(memory.Requests()); Assert.Equal("replacement", memory.Read(Contract, Date, 100)!.AuthorityHash); }
        Assert.Equal("ordinary", memory.Read(Contract, Date, 100)!.AuthorityHash);
        Assert.Throws<ArgumentException>(() => memory.RetireRun(Guid.Empty));
        Assert.Equal("ordinary", memory.Read(Contract, Date, 100)!.AuthorityHash);
    }

    [Fact]
    public void Financial_retirement_removes_only_the_exact_request_and_reclaims_both_caps()
    {
        var memory = new EsDailySnapshotFinancialMemory(); var requests = Enumerable.Range(0, 64).Select(i => Request("run-" + i)).ToArray();
        foreach (var request in requests) { memory.Schedule(request); memory.Publish(request, Financial(request)); }
        Assert.Equal(64, memory.Requests().Length);
        memory.Retire(requests[0]); Assert.Null(memory.Read(requests[0], 100)); Assert.Equal(63, memory.Requests().Length);
        var replacement = Request("replacement"); memory.Schedule(replacement); var value = Financial(replacement); memory.Publish(replacement, value);
        Assert.Equal(64, memory.Requests().Length); Assert.Same(value, memory.Read(replacement, 100));
        foreach (var request in requests.Skip(1)) Assert.NotNull(memory.Read(request, 100));
        memory.Retire(requests[0]); Assert.Equal(64, memory.Requests().Length);
    }

    [Fact]
    public async Task Expired_captured_scope_cannot_read_or_publish_into_the_default_partition()
    {
        var memory = new EsDailySnapshotPreparationMemory(); memory.Publish(Projection("ordinary"));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending;
        using (FinancialDecisionStateScope.Enter(Guid.NewGuid()))
            pending = Task.Run(async () => { await release.Task; memory.Publish(Projection("expired")); });
        release.SetResult();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);
        Assert.Equal("ordinary", memory.Read(Contract, Date, 100)!.AuthorityHash);
    }
}
