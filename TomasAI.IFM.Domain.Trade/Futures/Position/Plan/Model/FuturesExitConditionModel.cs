using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Plan.Model;
public static class FuturesExitConditionModel
{
    public static FuturesTradePlanDecision Evaluate(StrategyPositionSnapshot position, decimal pnl, decimal forwardChange, TradePlanParameters parameters, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(position);
        if (!position.IsOpen || position.Phase == StrategyPositionPhase.Close)
            return new(TradePlanState.Closed, TradePlanAction.None, false, "PLAN.CLOSED", "Position is closed.");
        if (position.DailyFuturesEntry is { } entry)
        {
            if (entry.EsDaily is { } es)
            {
                var reason = Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyMonitoring.MatchesPosition(position)
                    ? position.EsDailyMonitoring!.ExitReason : "ENTRY.PROTECTION.HANDOFF_UNVERIFIED";
                reason ??= nowUtc >= es.FlattenAtUtc ? "PLAN.ES_DAILY.SESSION_FLATTEN" : null;
                return reason is not null
                    ? new(TradePlanState.ExitRequired, TradePlanAction.ExitAtMarket, true, reason, "Frozen ES/Daily policy requested closure of actual filled exposure.")
                    : new(TradePlanState.Normal, TradePlanAction.Monitor, false, "PLAN.ES_DAILY.MONITOR", "Frozen full-threshold trail and native/price target are being monitored.");
            }
            if (entry.Morning is { } morning)
            {
                var monitor = position.MorningMonitoring;
                var reason = monitor?.ExitReason;
                if (!Strategy.Workflow.IntrinsicTime.Morning.EsMorningMonitoring.MatchesPosition(position))
                    reason = "ENTRY.PROTECTION.HANDOFF_UNVERIFIED";
                if (reason is not null)
                    return new(TradePlanState.ExitRequired, TradePlanAction.ExitAtMarket, true, reason,
                        "Frozen morning policy requested automatic closure of actual filled exposure.");
                if (nowUtc >= morning.FlattenAtUtc)
                    return new(TradePlanState.ExitRequired, TradePlanAction.ExitAtMarket, true,
                        "PLAN.MORNING.SESSION_FLATTEN", "Morning futures reached the frozen exchange-calendar cutoff.");
                return new(TradePlanState.Normal, TradePlanAction.Monitor, false,
                    "PLAN.MORNING.MONITOR", "Frozen post-fill trail and originating native detector are being monitored.");
            }
            if (nowUtc >= DailyFuturesSession.FlattenUtc(entry.ValueDate))
                return new(TradePlanState.ExitRequired, TradePlanAction.ExitAtMarket, true, "PLAN.DAILY.SESSION_FLATTEN", "Daily ATR futures must be flat by 15:55 America/New_York.");
            return new(TradePlanState.Normal, TradePlanAction.Monitor, false, "PLAN.DAILY.ATR_TRAIL", "Daily ATR futures exits use the tightening trail or the 15:55 session flatten.");
        }
        if (nowUtc - position.AsOfUtc > TimeSpan.FromSeconds(parameters.MaximumDataAgeSeconds))
            return new(TradePlanState.Hold, TradePlanAction.Hold, false, "PLAN.DATA.STALE", "Market data is stale.");
        if (-pnl >= parameters.MaximumLoss || -(pnl + forwardChange) >= parameters.MaximumLoss)
            return new(TradePlanState.ExitRequired, TradePlanAction.ExitAtMarket, true, "PLAN.MAX_LOSS", "Current or forward loss reached maximum loss.");
        if (pnl >= parameters.ProfitTarget)
            return new(TradePlanState.ExitRequired, TradePlanAction.ExitAtLimit, true, "PLAN.PROFIT_TARGET", "Profit target was reached.");
        if (-pnl >= parameters.WarningLoss)
            return new(TradePlanState.Warning, TradePlanAction.Monitor, false, "PLAN.LOSS_WARNING", "Loss is inside the warning band.");
        return new(TradePlanState.Normal, TradePlanAction.Monitor, false, "PLAN.NORMAL", "Position remains inside configured limits.");
    }
}
