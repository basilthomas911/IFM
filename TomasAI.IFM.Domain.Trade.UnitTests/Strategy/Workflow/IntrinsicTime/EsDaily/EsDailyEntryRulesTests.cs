using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Model;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.TradeSelection;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyEntryRulesTests
{
    [Theory]
    [InlineData(EsDailyPolicyIds.MorningBear)]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public async Task Versioned_entry_geometry_uses_frozen_DC_membership_without_the_legacy_ATR_arm(string policy)
    {
        var at = new DateTime(2026, 11, 2, policy is EsDailyPolicyIds.Morning or EsDailyPolicyIds.MorningBear ? 15 : 19, 0, 0, DateTimeKind.Utc);
        var c = await TradeSelectionFixture.Command(policy == EsDailyPolicyIds.Morning ? "LongFuture" : "ShortFuture", atUtc: at, contractId: "ES20261218", esDailyPolicy: policy);
        var direction = policy is EsDailyPolicyIds.BearExtension or EsDailyPolicyIds.MorningBear ? -1 : 1;
        var price = policy == EsDailyPolicyIds.Morning ? 101.5m : direction > 0 ? 111m : 82m;
        var decision = new EsDailyEntryDecision
        {
            Id = Guid.NewGuid(), Accepted = true, Policy = policy, WaveDirection = direction,
            TradeDirection = policy == EsDailyPolicyIds.Morning ? 1 : -1, DcOrdinal = 2, SignalOrdinal = 3,
            DcNs = (at.AddMinutes(-25).Ticks - DateTime.UnixEpoch.Ticks) * 100, SignalNs = (at.Ticks - DateTime.UnixEpoch.Ticks) * 100,
            DcPrice = 100, Threshold = direction > 0 ? 10 : 15, SignalPrice = price,
            EntryFraction = policy == EsDailyPolicyIds.MorningBear ? .5m : policy == EsDailyPolicyIds.Morning ? .15m : null,
            TrailDistance = policy == EsDailyPolicyIds.MorningBear ? 40m : 15m,
            MorningBear = policy == EsDailyPolicyIds.MorningBear ? new(new() { Atr14=10,
                BarEndNs=(at.AddMinutes(-5)-DateTime.UnixEpoch).Ticks*100,
                PublishedNs=(at.AddMinutes(-4)-DateTime.UnixEpoch).Ticks*100 },new()) : null,
            SignalTarget = policy == EsDailyPolicyIds.BullFade ? (100 + price) / 2 : null,
            DcIndicators = new() { Ema20 = direction > 0 ? 102 : 98, Ema50 = 100, Ema200 = direction > 0 ? 98 : 102 }
        };
        var evidence = new EsDailyEntryEvidence
        {
            DecisionEventLogId = 77, DecisionSourceEventId = Guid.NewGuid(), DecisionStreamVersion = 3,
            SourceEpoch = Guid.NewGuid(), SessionId = new(Guid.NewGuid(), new(2026, 11, 2), "ES20261218", "RawWithInitialBarCalibration.v1"),
            Decision = decision, EntryWindowEndUtc = at.AddMinutes(30), FlattenAtUtc = at.AddHours(2)
        };
        var entry = new DailyFuturesEntryState { Policy = policy, DcTriggerId = Guid.NewGuid(), ContractId = "ES20261218", ValueDate = evidence.SessionId.Date,
            DcPrice = 100, Threshold = (decimal)decision.Threshold, EsDaily = evidence };
        var view = c.WorkflowView with { DailyFuturesEntry = entry };
        var regime = direction > 0 ? RegimeDirection.Up : RegimeDirection.Down;
        Assert.Null(DailyFuturesEntryRules.Rejection(view, regime, at));
        var selected = TradeSelectionEvaluator.Evaluate(c with { WorkflowView = view });
        Assert.Equal(Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.SelectionOutcome.Selected, selected.Outcome);
        if (policy == EsDailyPolicyIds.MorningBear)
        {
            var row = Assert.Single(selected.GlobalEvidence, x => x.RuleId == "G23");
            using var proof = System.Text.Json.JsonDocument.Parse(row.ActualJson);
            var expectedHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(MessagePack.MessagePackSerializer.Serialize(decision)));
            Assert.Equal(expectedHash, proof.RootElement.GetProperty("DecisionSha256").GetString());
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(System.Text.Json.JsonSerializer.Serialize(row)) <= 4096);
        }
        var envelope = Shared.Strategy.Workflow.IntrinsicTime.Model.StrategyStageResultEnvelope.CreateSelection(selected);
        var roundtrip = MessagePack.MessagePackSerializer.Deserialize<Shared.Strategy.Workflow.IntrinsicTime.Model.StrategyStageResultEnvelope>(
            MessagePack.MessagePackSerializer.Serialize(envelope));
        Assert.Equal(selected.Outcome, Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.TradeSelectionContracts.ReadResult(roundtrip).Outcome);
        var candidate = Assert.Single(selected.CandidateDecisions);
        Assert.Contains(candidate.RuleEvidence, row => row.RuleId == "C04P");
        var missingPolicy = selected with { CandidateDecisions = [candidate with { RuleEvidence = candidate.RuleEvidence.Where(row => row.RuleId != "C04P").ToArray() }] };
        Assert.Throws<Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.TradeSelectionValidationException>(() =>
            Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.TradeSelectionContracts.ReadResult(
                Shared.Strategy.Workflow.IntrinsicTime.Model.StrategyStageResultEnvelope.CreateSelection(missingPolicy)));
        Assert.Equal("TS.ES_DAILY.OPPORTUNITY_CONSUMED", DailyFuturesEntryRules.Rejection(view with { DailyFuturesEntry = entry with { Consumed = true } }, regime, at));
        Assert.Equal("TS.ES_DAILY.OUTSIDE_ENTRY_WINDOW", DailyFuturesEntryRules.Rejection(view, regime, evidence.EntryWindowEndUtc));
        Assert.NotNull(DailyFuturesEntryRules.Rejection(view with { DailyFuturesEntry = entry with { EsDaily = evidence with { Decision = decision with { TradeDirection = -decision.TradeDirection } } } }, regime, at));
    }
}
