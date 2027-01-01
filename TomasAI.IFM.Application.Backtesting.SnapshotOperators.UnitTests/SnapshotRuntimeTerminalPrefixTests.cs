using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;

public sealed class SnapshotRuntimeTerminalPrefixTests
{
    internal static EsDailyRuntimeGroupResult Run(Func<EsDailyStrategySnapshot, EsDailyStrategySnapshot>? change = null)
    {
        var original = SnapshotSemanticFixture.Inputs();
        var trigger = new EsDailySnapshotCaptureTrigger(original[0].Identity.Namespace, original[0].Identity.EvaluationScopeId, Guid.NewGuid(),
            "controlled-generation", 1407, At, At, SignalCreatedNs: At, OriginalCreatedOnNs: At, GeneratedNs: At);
        // This older controlled fixture predates explicit H2 qualification fields.
        // Declare its synthetic five-session qualified history rather than weakening production validation.
        var inputs = original.Select(s => s.Identity.StrategyCode == EsDailyStrategyCode.MorningBull ?
            s with { MorningBull = P(s.MorningBull.Value! with { History = P(s.MorningBull.Value!.History.Value! with
                { Qualified = P(new EsDailyFlag(true)), PriorSessions = N(5, "sessions") }) }) } : s);
        var facts = inputs.ToImmutableDictionary(s => s.Identity.StrategyCode, s =>
            s.Identity.StrategyCode == EsDailyStrategyCode.MorningBull ? change?.Invoke(s) ?? s :
            s with { Configuration = P(s.Configuration.Value! with { Enabled = P(new EsDailyFlag(false)) }) });
        var prepared = new EsDailyRuntimePreparedContext(facts.Values);
        var owner = new EsDailyRuntimeCaptureOwner();
        var group = owner.Capture(trigger, new("controlled-generation", 1407, At, facts), prepared);
        var before = EsDailyRuntimeHotPathScope.ForbiddenCalls;
        var result = new EsDailyRuntimeWorkflow(new(prepared), () => 1).Evaluate(group);
        Assert.Equal(before, EsDailyRuntimeHotPathScope.ForbiddenCalls);
        Assert.All(result.Decisions, d => Assert.NotEqual(EsDailyBusinessDecision.BlockedByUpstream, d.BusinessDecision));
        foreach (var snapshot in result.Group.Snapshots)
        {
            var actual = result.Decisions.Where(d => ReferenceEquals(d.Snapshot, snapshot)).ToArray();
            Assert.InRange(actual.Length, 1, 5);
            Assert.Equal(Enumerable.Range(1, actual.Length), actual.Select(d => (int)d.Operator));
            for (var i = 0; i < actual.Length; i++) Assert.Equal(actual.Take(i), actual[i].Previous);
        }
        return result;
    }

    static EsDailyRuntimeDecision[] Bull(EsDailyRuntimeGroupResult result) => result.Decisions
        .Where(d => d.Snapshot.Strategy == EsDailyStrategyCode.MorningBull).ToArray();
    static string Describe(EsDailyRuntimeDecision[] actual) => string.Join(" | ", actual.Select(d => d.Operator + ": " + d.ReasonCode + ": " + d.Explanation)) +
        (actual.LastOrDefault()?.Payload is EsDailyRuntimeSelectionPayload selection ? " Participation: " + string.Join(" | ", selection.Evidence.Assessments.Select(p => p.Snapshot.Strategy + ": " + p.ReasonCode + ": " + p.Explanation)) : "");

    [Fact]
    public void Regime_no_trade_is_the_only_processed_decision()
    {
        var result = Run(s => s with { MorningBull = P(s.MorningBull.Value! with
            { Wave = P(s.MorningBull.Value!.Wave.Value! with { Direction = P("Down") }) }) });
        var only = Assert.Single(Bull(result));
        Assert.Equal("RD.WAVE_DIRECTION", only.ReasonCode);
        Assert.Equal(EsDailyBusinessDecision.NotEligible, only.BusinessDecision);
        Assert.Equal(4, result.DecisionCount);
        Assert.All(result.Decisions, d => Assert.Equal(EsDailyOperator.RegimeDiscovery, d.Operator));
        Assert.DoesNotContain(result.Decisions, d => d.Payload is EsDailyRuntimeSelectionPayload);
    }

    [Fact]
    public void Regime_input_error_does_not_run_any_later_operator()
    {
        var result = Run(s => s with { DcIndicators = new() });
        var only = Assert.Single(Bull(result));
        Assert.Equal("RD.INPUT_UNAVAILABLE", only.ReasonCode);
        Assert.Equal(EsDailyBusinessDecision.InputUnavailable, only.BusinessDecision);
    }

    [Fact]
    public void Market_no_trade_retains_regime_and_market_only()
    {
        var result = Run(s => s with { Market = P(s.Market.Value! with { FeedHealthy = P(new EsDailyFlag(false)) }) });
        var actual = Bull(result);
        Assert.Equal(2, actual.Length);
        Assert.Equal(EsDailyBusinessDecision.Eligible, actual[0].BusinessDecision);
        Assert.Equal("MC.FEED_UNHEALTHY", actual[1].ReasonCode);
        Assert.Equal(5, result.DecisionCount);
    }

    [Fact]
    public void Unavailable_selection_retains_three_decisions_and_stops()
    {
        var result = Run(s => s with { MorningBull = P(s.MorningBull.Value! with { Features = new() }) });
        var actual = Bull(result);
        Assert.Equal(3, actual.Length);
        Assert.Equal(EsDailyBusinessDecision.Eligible, actual[0].BusinessDecision);
        Assert.Equal(EsDailyBusinessDecision.Eligible, actual[1].BusinessDecision);
        Assert.Equal(EsDailyOperator.TradeSelection, actual[2].Operator);
        Assert.Equal(EsDailyBusinessDecision.InputUnavailable, actual[2].BusinessDecision);
    }

    [Fact]
    public void Composition_error_retains_four_actual_decisions_and_never_runs_risk()
    {
        var result = Run(s => s with { Extensions = s.Extensions.Remove(EsDailyProtectionConstructionRecipeCodec.ExtensionKey) });
        var actual = Bull(result);
        Assert.True(actual.Length == 4, Describe(actual));
        Assert.Equal(EsDailyBusinessDecision.Selected, actual[2].BusinessDecision);
        Assert.Equal(EsDailyOperator.OrderComposition, actual[3].Operator);
        Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable, actual[3].BusinessDecision);
        Assert.DoesNotContain(result.Decisions, d => d.Operator == EsDailyOperator.RiskManagement);
    }

    [Fact]
    public void Qualifying_candidate_preserves_all_five_actual_decisions_and_risk_approval()
    {
        var actual = Bull(Run());
        Assert.True(actual.Length == 5, Describe(actual));
        Assert.True(actual[^1].BusinessDecision == EsDailyBusinessDecision.RiskApproved, Describe(actual));
        Assert.Equal(new[] { EsDailyBusinessDecision.Eligible, EsDailyBusinessDecision.Eligible,
            EsDailyBusinessDecision.Selected, EsDailyBusinessDecision.Composed, EsDailyBusinessDecision.RiskApproved },
            actual.Select(d => d.BusinessDecision!.Value));
        Assert.Equal(EsDailyOperator.RiskManagement, actual[^1].Operator);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void In_window_signal_does_not_require_a_post_open_dc(bool omitFlag)
    {
        var s = Input();
        var wave = s.MorningBull.Value!.Wave.Value! with
        {
            Dc = P(s.MorningBull.Value!.Wave.Value!.Dc.Value! with { EventNs = N(At - 600_000_000_000) }),
            DcInRth = omitFlag ? new() : P(new EsDailyFlag(false))
        };
        s = s with { MorningBull = P(s.MorningBull.Value! with { Wave = P(wave) }),
            DcIndicators = P(new EsDailyIndicatorFacts { Warm = P(new EsDailyFlag(true)), Valid = P(new EsDailyFlag(true)),
                Ema20 = F(3), Ema50 = F(2), Ema200 = F(1) }) };
        var result = EsDailySnapshotStages.Regime(s);
        Assert.Equal(EsDailyBusinessDecision.Eligible, result.Decision);
        Assert.DoesNotContain(result.Checks, c => c.RuleCode == "RD.DC_RTH");
        Assert.False(wave.DcInRth.Value?.Value ?? false);
    }
}
