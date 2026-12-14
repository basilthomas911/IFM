using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyMonitoringFrame(Guid SourceEpoch, string Contract, DateOnly Date, long Ordinal,
    long EventNs, decimal Price, long Size, bool BullExtension = false, int BullDirection = 0,
    bool BearExtension = false, int BearDirection = 0, bool SourceUnqualified = false);

/// <summary>Lossless actual-fill-anchored exits with durable cash high-water marks for the morning short.</summary>
public static class EsDailyMonitoring
{
    public static EsDailyPositionMonitoring Start(EsDailyEntryEvidence evidence, Guid executionId, decimal fill,
        long fillNs, long firstEligibleOrdinal, decimal approvedDistance, bool verifiedAnchor, DateTime authorizationEndUtc, decimal openingCostsUsd = 0)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var decision = evidence.Decision; var direction = Direction(decision.Policy);
        var morningBear = decision.Policy == EsDailyPolicyIds.MorningBear;
        if (morningBear && (decision.MorningBear?.Policy is not { IsResearchedPolicy: true } || openingCostsUsd < 0))
            throw new ArgumentException("ES_DAILY.MORNING_BEAR_FILL_POLICY_INVALID");
        if (!decision.Accepted || decision.Id == Guid.Empty || decision.TradeDirection != direction || executionId == Guid.Empty
            || evidence.SourceEpoch == Guid.Empty || fill <= 0 || fill % .25m != 0 || fillNs < decision.SignalNs
            || firstEligibleOrdinal <= decision.SignalOrdinal || decision.TrailDistance <= 0 || decision.TrailDistance % .25m != 0
            || evidence.EntryWindowEndUtc.Kind != DateTimeKind.Utc || evidence.FlattenAtUtc.Kind != DateTimeKind.Utc
            || authorizationEndUtc.Kind != DateTimeKind.Utc || decision.Threshold <= 0)
            throw new ArgumentException("ES_DAILY.FILL_EVIDENCE_INVALID");
        var required = morningBear ? decision.MorningBear!.Policy.TrailingDrawdownUsd / 50m : (decimal)(Math.Ceiling((decision.Threshold - 1e-10) * 4) / 4);
        if (decision.TrailDistance != required || decision.Policy is EsDailyPolicyIds.BearExtension or EsDailyPolicyIds.MorningBear && decision.Threshold != 15)
            throw new ArgumentException("ES_DAILY.FROZEN_TRAIL_INVALID");
        var at = DateTime.UnixEpoch.AddTicks(fillNs / 100);
        var target = decision.Policy == EsDailyPolicyIds.BearExtension ? fill - 7.5m : decision.SignalTarget;
        var cash = morningBear ? new EsDailyCashDrawdown(decision.MorningBear!.Policy.TrailingDrawdownUsd, openingCostsUsd, 0) : null;
        var reason = !verifiedAnchor ? "ENTRY.PROTECTION.HANDOFF_UNVERIFIED"
            : at >= evidence.EntryWindowEndUtc || at >= evidence.FlattenAtUtc || at >= authorizationEndUtc ? "ENTRY.PROTECTION.LATE_FILL"
            : !morningBear && (target is null || direction * (target.Value - fill) <= 0) ? "ENTRY.PROTECTION.TARGET_PASSED"
            : approvedDistance < required ? "ENTRY.PROTECTION.RISK_EXCEEDED"
            : cash is not null && cash.OpeningCostsUsd >= cash.MaximumUsd ? "PLAN.ES_DAILY.TRAILING_DRAWDOWN" : null;
        return new()
        {
            DecisionId = decision.Id, Policy = decision.Policy, Contract = evidence.SessionId.Contract, Date = evidence.SessionId.Date,
            SourceEpoch = evidence.SourceEpoch, Direction = direction, ExecutionId = executionId, FillNs = fillNs, FillPrice = fill,
            TrailDistance = required, Extreme = fill, Stop = cash is null ? fill - direction * required : CashStop(fill, cash), Target = target, CashDrawdown = cash,
            LastOrdinal = firstEligibleOrdinal - 1, LastNs = fillNs, LastPrice = fill,
            FlattenUtc = evidence.FlattenAtUtc, ExitReason = reason, ExitNs = reason is null ? null : fillNs
        };
    }

    public static EsDailyPositionMonitoring Observe(EsDailyPositionMonitoring state, EsDailyMonitoringFrame frame)
    {
        Validate(state);
        var original = (frame.SourceEpoch, frame.Contract, frame.Date, frame.Ordinal, frame.EventNs, frame.Price, frame.Size,
            frame.BullExtension, frame.BullDirection, frame.BearExtension, frame.BearDirection);
        var hash = Convert.ToHexStringLower(SHA256.HashData(frame.SourceUnqualified
            ? MessagePackSerializer.Serialize((original, true)) : MessagePackSerializer.Serialize(original)));
        if (frame.Ordinal == state.LastOrdinal)
        {
            if (state.LastFrameHash != hash) throw new InvalidDataException("ES_DAILY.MONITOR_CONFLICTING_DUPLICATE");
            return state;
        }
        if (frame.SourceEpoch != state.SourceEpoch || frame.Contract != state.Contract || frame.Date != state.Date
            || frame.Ordinal != state.LastOrdinal + 1 || frame.EventNs < state.FillNs || frame.EventNs < state.LastNs
            || frame.Price <= 0 || frame.Price % .25m != 0 || frame.Size <= 0)
            return Protect(state, "ENTRY.PROTECTION.HANDOFF_UNVERIFIED", frame.EventNs);
        if (frame.SourceUnqualified)
            return state with
            {
                LastOrdinal = frame.Ordinal, LastNs = frame.EventNs, LastPrice = frame.Price, LastFrameHash = hash,
                ExitReason = state.ExitReason ?? "ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE",
                ExitOrdinal = state.ExitReason is null ? frame.Ordinal : state.ExitOrdinal,
                ExitNs = state.ExitReason is null ? frame.EventNs : state.ExitNs
            };
        var extreme = state.Direction > 0 ? Math.Max(state.Extreme, frame.Price) : Math.Min(state.Extreme, frame.Price);
        var cash = state.CashDrawdown is { } prior
            ? prior with { PeakMarkedPnl = Math.Max(prior.PeakMarkedPnl, (state.FillPrice - frame.Price) * 50m - prior.OpeningCostsUsd) }
            : null;
        var stop = cash is null ? extreme - state.Direction * state.TrailDistance : CashStop(state.FillPrice, cash);
        stop = state.Direction > 0 ? Math.Max(stop, state.Stop) : Math.Min(stop, state.Stop);
        var target = state.Policy switch
        {
            EsDailyPolicyIds.Morning => frame.BullExtension && frame.BullDirection == 1,
            EsDailyPolicyIds.MorningBear => frame.BearExtension && frame.BearDirection == -1,
            _ => state.Target is { } price && state.Direction * (frame.Price - price) >= 0
        };
        var reason = state.ExitReason ?? (state.Direction * (frame.Price - stop) <= 0 ? cash is null ? "PLAN.ES_DAILY.TRAILING_STOP" : "PLAN.ES_DAILY.TRAILING_DRAWDOWN"
            : target ? state.Policy is EsDailyPolicyIds.Morning or EsDailyPolicyIds.MorningBear ? "PLAN.ES_DAILY.NATIVE_EXTENSION" : "PLAN.ES_DAILY.PRICE_TARGET"
            : DateTime.UnixEpoch.AddTicks(frame.EventNs / 100) >= state.FlattenUtc ? "PLAN.ES_DAILY.SESSION_FLATTEN" : null);
        return state with
        {
            Extreme = extreme, Stop = stop, CashDrawdown = cash, LastOrdinal = frame.Ordinal, LastNs = frame.EventNs, LastPrice = frame.Price, LastFrameHash = hash,
            ExitReason = reason, ExitOrdinal = state.ExitReason is null && reason is not null ? frame.Ordinal : state.ExitOrdinal,
            ExitNs = state.ExitReason is null && reason is not null ? frame.EventNs : state.ExitNs
        };
    }

    public static EsDailyPositionMonitoring OnClock(EsDailyPositionMonitoring state, DateTime nowUtc)
    {
        Validate(state);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("ES_DAILY.MONITOR_CLOCK_NOT_UTC");
        return nowUtc >= state.FlattenUtc ? Protect(state, "PLAN.ES_DAILY.SESSION_FLATTEN", (nowUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100) : state;
    }
    public static bool MatchesPosition(StrategyPositionSnapshot position)
    {
        if (position.DailyFuturesEntry?.EsDaily is not { } evidence || position.EsDailyMonitoring is not { } monitor
            || position.Legs.Length != 1 || monitor.Policy != evidence.Decision.Policy || monitor.DecisionId != evidence.Decision.Id
            || monitor.Contract != evidence.SessionId.Contract || monitor.Date != evidence.SessionId.Date
            || monitor.SourceEpoch != evidence.SourceEpoch || monitor.FlattenUtc != evidence.FlattenAtUtc
            || monitor.Direction != Math.Sign(position.Legs[0].SignedQuantity) || monitor.FillPrice != position.Legs[0].OpeningPrice)
            return false;
        try { Validate(monitor); return true; }
        catch (Exception error) when (error is ArgumentException or InvalidDataException) { return false; }
    }
    public static void Validate(EsDailyPositionMonitoring state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Direction != Direction(state.Policy) || state.DecisionId == Guid.Empty || state.ExecutionId == Guid.Empty
            || state.SourceEpoch == Guid.Empty || state.FillNs <= 0 || state.FillPrice <= 0 || state.TrailDistance <= 0
            || state.TrailDistance % .25m != 0 || state.LastOrdinal < 0 || state.FlattenUtc.Kind != DateTimeKind.Utc
            || state.Direction * (state.Extreme - state.FillPrice) < 0 || state.Stop != (state.CashDrawdown is { } cash ? CashStop(state.FillPrice, cash) : state.Extreme - state.Direction * state.TrailDistance))
            throw new InvalidDataException("ES_DAILY.MONITOR_CHECKPOINT_INVALID");
        if (state.Policy == EsDailyPolicyIds.MorningBear
            ? state.CashDrawdown is not { MaximumUsd: 2000m, OpeningCostsUsd: >= 0, PeakMarkedPnl: >= 0 } c
                || state.TrailDistance != 40m || state.Target is not null
                || c.PeakMarkedPnl != Math.Max(0, (state.FillPrice - state.Extreme) * 50m - c.OpeningCostsUsd)
            : state.CashDrawdown is not null)
            throw new InvalidDataException("ES_DAILY.CASH_DRAWDOWN_CHECKPOINT_INVALID");
    }
    static decimal CashStop(decimal fill, EsDailyCashDrawdown cash)
        => fill + (cash.MaximumUsd - cash.OpeningCostsUsd - cash.PeakMarkedPnl) / 50m;
    static EsDailyPositionMonitoring Protect(EsDailyPositionMonitoring state, string reason, long ns)
        => state.ExitReason is not null ? state : state with { ExitReason = reason, ExitNs = ns };
    static int Direction(string policy) => policy switch
    { EsDailyPolicyIds.Morning => 1, EsDailyPolicyIds.MorningBear or EsDailyPolicyIds.BullFade or EsDailyPolicyIds.BearExtension => -1, _ => throw new ArgumentException("ES_DAILY.MONITOR_POLICY_UNKNOWN") };
}
