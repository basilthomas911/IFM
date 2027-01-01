using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>New-policy geometry only; the Function actor independently verifies its committed source receipt.</summary>
public static class EsDailyEntryRules
{
    public static string? Rejection(IntrinsicTimeStrategyWorkflowView view, RegimeDirection regimeDirection, DateTime atUtc)
    {
        var entry = view.DailyFuturesEntry!; var evidence = entry.EsDaily!; var decision = evidence.Decision;
        if (atUtc.Kind != DateTimeKind.Utc || view.EntityId.ItiSignalEntityId.TimePeriod != TimeFrameType.Daily || entry.Morning is not null
            || evidence.DecisionEventLogId <= 0 || evidence.DecisionStreamVersion <= 0 || evidence.DecisionSourceEventId == Guid.Empty
            || evidence.DetectorPolicy != EsDailyPolicyIds.Detector || evidence.SourceEpoch == Guid.Empty
            || evidence.SessionId.Contract != entry.ContractId || evidence.SessionId.Date != entry.ValueDate
            || entry.Policy != decision.Policy || entry.DcPrice != decision.DcPrice || Math.Abs((double)entry.Threshold - decision.Threshold) > 1e-10
            || !decision.Accepted || decision.Id == Guid.Empty || decision.SignalOrdinal <= decision.DcOrdinal || decision.SignalNs < decision.DcNs)
            return "TS.ES_DAILY.EVIDENCE_INVALID";
        if (entry.Consumed || entry.OpeningWorkflowId is { } opening && opening != view.WorkflowId.Value)
            return "TS.ES_DAILY.OPPORTUNITY_CONSUMED";
        var nowNs = (atUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        if (evidence.EntryWindowEndUtc.Kind != DateTimeKind.Utc || evidence.FlattenAtUtc.Kind != DateTimeKind.Utc
            || nowNs < decision.SignalNs || atUtc >= evidence.EntryWindowEndUtc || atUtc >= evidence.FlattenAtUtc)
            return "TS.ES_DAILY.OUTSIDE_ENTRY_WINDOW";
        var bullish = decision.DcIndicators.Ema20 > decision.DcIndicators.Ema50 && decision.DcIndicators.Ema50 > decision.DcIndicators.Ema200;
        var bearish = decision.DcIndicators.Ema20 < decision.DcIndicators.Ema50 && decision.DcIndicators.Ema50 < decision.DcIndicators.Ema200;
        if (decision.Policy == EsDailyPolicyIds.Morning)
        {
            if (!bullish || decision.WaveDirection != 1 || decision.TradeDirection != 1 || regimeDirection != RegimeDirection.Up
                || decision.EntryFraction is not (.15m or .25m)
                || (double)decision.SignalPrice < (double)decision.DcPrice + (double)decision.EntryFraction.Value * decision.Threshold)
                return "TS.ES_DAILY.MORNING_GEOMETRY_INVALID";
        }
        else if (decision.Policy == EsDailyPolicyIds.MorningBear)
        {
            var signal = decision.MorningBear?.SignalIndicators;
            if (!bearish || decision.WaveDirection != -1 || decision.TradeDirection != -1 || regimeDirection != RegimeDirection.Down
                || decision.Threshold != 15 || decision.EntryFraction != .5m || decision.SignalTarget is not null
                || decision.MorningBear?.Policy is not { IsResearchedPolicy: true } || signal is null
                || !double.IsFinite(signal.Atr14) || signal.Atr14 < 10 || signal.PublishedNs > decision.SignalNs
                || signal.BarEndNs <= 0 || signal.PublishedNs < signal.BarEndNs || decision.TrailDistance != decision.MorningBear!.Policy.TrailingDrawdownUsd/50m
                || (double)decision.SignalPrice > (double)decision.DcPrice - .5 * decision.Threshold)
                return "TS.ES_DAILY.MORNING_BEAR_GEOMETRY_INVALID";
        }
        else if (decision.Policy == EsDailyPolicyIds.BullFade)
        {
            if (!bullish || decision.WaveDirection != 1 || decision.TradeDirection != -1 || regimeDirection != RegimeDirection.Up
                || decision.SignalTarget != (decision.DcPrice + decision.SignalPrice) / 2)
                return "TS.ES_DAILY.BULL_FADE_GEOMETRY_INVALID";
        }
        else if (decision.Policy == EsDailyPolicyIds.BearExtension)
        {
            if (!bearish || decision.WaveDirection != -1 || decision.TradeDirection != -1 || regimeDirection != RegimeDirection.Down
                || decision.Threshold != 15 || decision.SignalTarget is not null)
                return "TS.ES_DAILY.BEAR_EXTENSION_GEOMETRY_INVALID";
        }
        else return "TS.ES_DAILY.POLICY_UNKNOWN";
        return null;
    }
}
