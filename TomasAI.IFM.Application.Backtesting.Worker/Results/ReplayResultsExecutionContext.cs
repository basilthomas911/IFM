using System.Globalization;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

/// <summary>Projects already authenticated accepted trade evidence; never looks up current indicators.</summary>
internal static class ReplayResultsExecutionContext
{
    internal static BacktestingResultExecutionContext Capture(EstablishedTradeDefinition trade, StrategyPositionSnapshot position,
        Guid verifiedOpeningWorkflowId, DateTimeOffset cutoff)
    {
        var evidence = trade.DailyFuturesEntry?.EsDaily;
        if (evidence is null || verifiedOpeningWorkflowId == Guid.Empty || position.Id != StrategyPositionId.Create(trade.Id, trade.StrategyKind)
            || trade.OriginalFills.Length == 0 || evidence.Decision.Id == Guid.Empty
            || position.DailyFuturesEntry?.EsDaily is { } positioned
                && !MessagePackSerializer.Serialize(positioned).SequenceEqual(MessagePackSerializer.Serialize(evidence)))
            throw new InvalidDataException("BACKTEST.RESULTS.EXECUTION_CONTEXT_OWNER_MISMATCH");
        var decision = evidence.Decision; var indicators = decision.DcIndicators;
        var qualifiedDc = indicators.EmaEventLogId > 0 && indicators.AtrEventLogId > 0 && indicators.BarEndNs > 0
            && indicators.PublishedNs >= indicators.BarEndNs && indicators.PublishedNs <= decision.DcNs
            && new[] { indicators.Ema20, indicators.Ema50, indicators.Ema200, indicators.Atr14 }.All(value => double.IsFinite(value) && value > 0);
        var dc = qualifiedDc ? new BacktestingResultIndicatorContext("Available", Number(indicators.Ema20), Number(indicators.Ema50), Number(indicators.Ema200), Number(indicators.Atr14),
            At(indicators.BarEndNs), At(indicators.PublishedNs), indicators.EmaEventLogId, indicators.AtrEventLogId,
            $"CommittedDecision/{evidence.DecisionEventLogId}/{evidence.DecisionStreamVersion}/{decision.Id:N}", null)
            : BacktestingResultExecutionAccounting.Unavailable("Original committed decision does not contain a qualified complete DC indicator receipt.");
        var coverage = new Dictionary<string, string>
        {
            ["accounting"] = "Actual accepted opening/closing fills through the selected cutoff; quantity-weighted prices; realized average-cost gross and all fill commissions once. Final outcome only when fully closed.",
            ["dcIndicators"] = qualifiedDc ? "Frozen in the exact committed decision verified against accepted order, execution component and opening workflow." : "Unavailable in original committed decision.",
            ["emaStateAtDc"] = qualifiedDc ? "Strict EMA20/EMA50/EMA200 ordering from the authenticated frozen DC receipt; equal or mixed ordering is RangeBound." : "Unavailable: original committed decision has no qualified complete DC indicator receipt.",
            ["entryIndicators"] = "Unavailable: qualified completed-bar context at first accepted opening fill was not captured; no latest-indicator substitution.",
            ["initialApprovedStop"] = "Unavailable: initial approved risk-stop distance is not a field in this accepted result adapter; locked strategy threshold is separate.",
            ["submitAndAcknowledgement"] = "Unavailable: exact original submit/acknowledgement timestamps are not supplied by this result adapter."
        };
        string? exit = null, stop = null; DateTimeOffset? exitAt = null, observedAt = null;
        if (position.EsDailyMonitoring is { } monitor)
        {
            var fill = trade.OriginalFills.SingleOrDefault(value => value.ExecutionFillId == monitor.ExecutionId);
            if (fill is null || monitor.DecisionId != decision.Id || monitor.Policy != decision.Policy || monitor.Contract != evidence.SessionId.Contract
                || monitor.Date != evidence.SessionId.Date || monitor.SourceEpoch != evidence.SourceEpoch || monitor.Direction != decision.TradeDirection
                || monitor.FlattenUtc != evidence.FlattenAtUtc || monitor.TrailDistance != decision.TrailDistance
                || monitor.FillPrice != fill.Price || monitor.FillNs != (fill.FilledAtUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100)
                throw new InvalidDataException("BACKTEST.RESULTS.MONITOR_CONTEXT_OWNER_MISMATCH");
            EsDailyMonitoring.Validate(monitor);
            if (position.AsOfUtc.Kind == DateTimeKind.Utc && position.AsOfUtc <= cutoff.UtcDateTime && monitor.LastNs <= (cutoff.UtcTicks - DateTime.UnixEpoch.Ticks) * 100)
            {
                observedAt = new(position.AsOfUtc); stop = Number(monitor.Stop);
                if (monitor.ExitReason is not null && monitor.ExitNs is { } exitNs && At(exitNs) <= cutoff) { exit = monitor.ExitReason; exitAt = At(exitNs); }
                coverage["monitor"] = "Committed canonical position monitor bound to the exact decision, source epoch and accepted opening fill; original position observation timestamp retained.";
            }
            else coverage["monitor"] = "Unavailable at selected cutoff: current canonical observation is later than the bounded read.";
        }
        else coverage["monitor"] = "Unavailable: canonical position has no ES/Daily monitoring evidence.";
        return new()
        {
            DcAtUtc = At(decision.DcNs), DcPrice = decision.DcNs > 0 && decision.DcPrice > 0 ? Number(decision.DcPrice) : null,
            SignalAtUtc = At(decision.SignalNs), SignalPrice = decision.SignalNs > 0 && decision.SignalPrice > 0 ? Number(decision.SignalPrice) : null,
            LockedThreshold = double.IsFinite(decision.Threshold) && decision.Threshold > 0 ? Number(decision.Threshold) : null,
            EntryFraction = decision.EntryFraction is { } fraction ? Number(fraction) : null,
            TrailDistance = decision.TrailDistance > 0 ? Number(decision.TrailDistance) : null, SignalTargetPrice = decision.SignalTarget is { } target ? Number(target) : null,
            AtDc = dc, AtEntry = BacktestingResultExecutionAccounting.Unavailable(coverage["entryIndicators"]),
            ExitReason = exit, ExitReasonAtUtc = exitAt, CurrentStopPrice = stop, PositionObservedAtUtc = observedAt, Coverage = coverage,
            Evidence = new Dictionary<string, string>
            {
                ["emaStateAtDc"] = !qualifiedDc ? "Unavailable"
                    : indicators.Ema20 > indicators.Ema50 && indicators.Ema50 > indicators.Ema200 ? "StronglyBullish"
                    : indicators.Ema20 < indicators.Ema50 && indicators.Ema50 < indicators.Ema200 ? "StronglyBearish" : "RangeBound",
                ["decisionEventLogId"] = evidence.DecisionEventLogId.ToString(CultureInfo.InvariantCulture),
                ["decisionStreamVersion"] = evidence.DecisionStreamVersion.ToString(CultureInfo.InvariantCulture),
                ["decisionSourceEventId"] = evidence.DecisionSourceEventId.ToString("N"), ["decisionId"] = decision.Id.ToString("N"),
                ["openingWorkflowId"] = verifiedOpeningWorkflowId.ToString("N"), ["openingExecutionAttemptId"] = trade.ExecutionAttemptId.ToString("N"),
                ["positionId"] = position.Id.Format(), ["positionSequence"] = position.PositionSequence.ToString(CultureInfo.InvariantCulture),
                ["routeGeneration"] = position.RouteGeneration.ToString(CultureInfo.InvariantCulture), ["sessionId"] = evidence.SessionId.Format()
            }
        };
    }
    static DateTimeOffset? At(long ns) => ns <= 0 ? null : DateTimeOffset.UnixEpoch.AddTicks(ns / 100);
    static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    static string Number(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}
