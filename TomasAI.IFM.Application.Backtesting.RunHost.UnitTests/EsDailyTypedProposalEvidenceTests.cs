using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using System.Collections.Immutable;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyTypedProposalEvidenceTests
{
    sealed class MustRemainTyped : IEsDailyRuntimeSourceAudit
    {
        public string ExtensionKey => "Tests.MustRemainTyped";
        public EsDailyCanonicalValue MaterializeValue() => throw new InvalidOperationException("Ordinary evaluation encoded its source audit.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoTrade_does_not_wait_for_or_encode_unrelated_audit(bool accepted)
    {
        var observed = 0;
        var drains = 0;
        var handoff = Substitute.For<IEsDailySnapshotPostDecisionHandoff>();
        var binding = new EsDailyTypedFinancialBinding(
            (_, _) => throw new InvalidOperationException("SQL-backed authority reader must not run."),
            Substitute.For<IEsDailySnapshotDecisionSink>(),
            _ => { drains++; throw new InvalidOperationException("Unrelated audit must not gate evaluation."); },
            handoff, _ => ValueTask.CompletedTask, CancellationToken.None,
            observeRuntime: runtime => { observed++; Assert.Equal(20, runtime.DecisionCount); return accepted; },
            readCachedAuthority: trigger => EsDailySnapshotFinancialProjection.Missing(
                new(trigger.Namespace, trigger.EvaluationScopeId, "ES", new(2026, 11, 4)), 1));
        var adapter = new EsDailyTypedFinancialAdapter(new(() => 1), new(128, 1048576, 100000), binding);
        var result = await adapter.EvaluateAsync(new("Tests", Guid.NewGuid().ToString("D"), Guid.NewGuid(), "epoch", 1, 1, 1),
            new(null, []), sourceAudit: new MustRemainTyped());
        Assert.Equal(1, observed);
        Assert.Equal(0, drains);
        Assert.Null(result.RecordedGroup);
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
        Assert.Equal(accepted ? EsDailyTypedRecordingState.Pending : EsDailyTypedRecordingState.Failed, result.RecordingState);
        Assert.All(result.Evaluation.Runtime.Group.Snapshots, s => Assert.Null(s.Facts.SnapshotHash));
        await handoff.DidNotReceive().DispatchAsync(Arg.Any<EsDailyStrategySnapshot>(), Arg.Any<ImmutableArray<EsDailyOperatorResult>>(), Arg.Any<CancellationToken>());
    }
}
