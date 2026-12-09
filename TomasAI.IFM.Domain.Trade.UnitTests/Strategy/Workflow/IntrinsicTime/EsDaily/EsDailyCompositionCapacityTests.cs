using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer;
using Composer = TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.OrderComposer;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyCompositionCapacityTests
{
    [Fact]
    public void Analysis_NoTrade_cannot_release_capacity_owned_by_an_actual_ES_Daily_entry()
    {
        var view = new Shared.Strategy.Workflow.IntrinsicTime.Model.IntrinsicTimeStrategyWorkflowView
        {
            Status = WorkflowStrategyMachineStatus.Completed, Outcome = StrategyWorkflowOutcome.NoTrade,
            DailyFuturesEntry = new DailyFuturesEntryState { EsDaily = new() }
        };
        Assert.True(global::TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyCapacitySettlementService.DefinitiveNoTrade(view));
        Assert.False(global::TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyCapacitySettlementService.DefinitiveNoTrade(view with { AnalysisOnly = true }));
    }

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning, "LongFuture")]
    [InlineData(EsDailyPolicyIds.BullFade, "ShortFuture")]
    [InlineData(EsDailyPolicyIds.BearExtension, "ShortFuture")]
    public async Task Planned_loss_uses_the_same_tick_rounded_distance_as_actual_fill_monitoring(string policy, string variant)
    {
        var request = await CompositionFixture.Command(variant);
        var composer = new Composer(new Black76ComposerPricer());
        request = request with { WorkflowView = request.WorkflowView with
        {
            DailyFuturesEntry = new DailyFuturesEntryState { Threshold = 10.01m,
                EsDaily = new() { Decision = new() { Id = Guid.NewGuid(), Policy = policy, Accepted = true, TrailDistance = 10.25m } } }
        } };
        var rounded = composer.Calculate(request).Candidate!;
        var legacy = composer.Calculate(request with { WorkflowView = request.WorkflowView with
        { DailyFuturesEntry = request.WorkflowView.DailyFuturesEntry! with { EsDaily = null } } }).Candidate!;
        Assert.NotNull(rounded);
        Assert.NotNull(legacy);
        Assert.Equal(12m, rounded.RiskEvidence.PlannedLoss - legacy.RiskEvidence.PlannedLoss);
    }

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning, "LongFuture")]
    [InlineData(EsDailyPolicyIds.BullFade, "ShortFuture")]
    [InlineData(EsDailyPolicyIds.BearExtension, "ShortFuture")]
    public async Task Deep_displayed_liquidity_cannot_raise_the_ES_Daily_candidate_above_one_contract(string policy, string variant)
    {
        var request = await CompositionFixture.Command(variant);
        var composer = new Composer(new Black76ComposerPricer());
        var legacy = composer.Calculate(request);
        Assert.NotNull(legacy.Candidate);
        Assert.True(legacy.Candidate.LiquidityCapacityUnits > 1);
        request = request with { WorkflowView = request.WorkflowView with
        {
            DailyFuturesEntry = new DailyFuturesEntryState { Threshold = 15,
                EsDaily = new() { Decision = new() { Id = Guid.NewGuid(), Policy = policy, Accepted = true, TrailDistance = 15 } } }
        } };
        var result = composer.Calculate(request);
        Assert.NotNull(result.Candidate);
        Assert.Equal(1, result.Candidate.LiquidityCapacityUnits);
        Assert.NotEqual(legacy.Candidate.CandidateHash, result.Candidate.CandidateHash);
    }
}
