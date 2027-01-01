using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyTypedRunSelectionTests
{
    [Fact]
    public void Actual_runtime_publications_cannot_reenable_unselected_strategies()
    {
        var trigger = new EsDailySnapshotCaptureTrigger("Tests", Guid.NewGuid().ToString("D"), Guid.NewGuid(), "epoch", 1, 1, 1,
            InstrumentFacts: EsDailyField<EsDailyInstrumentSession>.Present(new()
            { Contract = EsDailyField<string>.Present("ES"), ValueDate = EsDailyField<string>.Present("2026-11-04") }));
        var config = EsDailyField<EsDailyResolvedConfiguration>.Present(new()
        { Enabled = EsDailyField<EsDailyFlag>.Present(new(true)) });
        var original = new EsDailySnapshotAuxiliaryPublication(trigger.Namespace, trigger.EvaluationScopeId, "ES", "2026-11-04", "ActualRuntimeConfig", 1, 0,
            Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(s => s, _ => new EsDailySnapshotAuxiliaryTarget { Configuration = config }));
        var selected = EsDailyTypedRunSelection.Apply([original], [EsDailyStrategyCode.MorningBull]);
        var actual = EsDailySnapshotFinancialProjection.Missing(new(trigger.Namespace, trigger.EvaluationScopeId, "ES", new(2026, 11, 4)), 1);
        var inputs = EsDailyTypedSnapshotInputs.WithActualFinancialAuthority(trigger, null, selected, [], actual);
        var result = new EsDailyTypedWorkflowSession(() => 1).Evaluate(trigger, inputs);
        Assert.Equal(4, result.Runtime.SnapshotCount);
        Assert.Equal(20, result.Runtime.DecisionCount);
        foreach (var snapshot in result.Runtime.Group.Snapshots)
            Assert.Equal(snapshot.Strategy == EsDailyStrategyCode.MorningBull, snapshot.Facts.Configuration.Value!.Enabled.Value!.Value);
        Assert.All(original.Targets.Values, target => Assert.True(target.Configuration!.Value!.Enabled.Value!.Value));
    }
}
