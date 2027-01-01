using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyMonitoringFrame(Guid SourceEpoch, string Contract, DateOnly Date, long Ordinal,
    long EventNs, decimal Price, long Size, bool BullExtension = false, int BullDirection = 0,
    bool BearExtension = false, int BearDirection = 0, bool SourceUnqualified = false)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyTrendExtremeField? TrendExtremeField {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public long? ObservationAvailableNs {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? TrendExtremeCoverage {get;init;}
}

/// <summary>Lossless actual-fill-anchored exits with durable cash high-water marks for the morning short.</summary>
public static partial class EsDailyMonitoring
{
    public static EsDailyPositionMonitoring Start(EsDailyEntryEvidence evidence, Guid executionId, decimal fill,
        long fillNs, long firstEligibleOrdinal, decimal approvedDistance, bool verifiedAnchor, DateTime authorizationEndUtc, decimal openingCostsUsd = 0)
    {
        ArgumentNullException.ThrowIfNull(evidence);var decision=evidence.Decision;_=Direction(decision.Policy);
        if(decision.Policy==EsDailyPolicyIds.MorningBear&&(decision.MorningBear?.Policy is not { IsResearchedPolicy:true }||openingCostsUsd<0))throw new ArgumentException("ES_DAILY.MORNING_BEAR_FILL_POLICY_INVALID");
        if(!decision.Accepted)throw new ArgumentException("ES_DAILY.FILL_EVIDENCE_INVALID");
        return Start(new EsDailyFillProtectionInput(decision.Id,decision.Policy,evidence.SessionId.Contract,evidence.SessionId.Date,evidence.SourceEpoch,decision.TradeDirection,decision.SignalOrdinal,decision.SignalNs,decision.Threshold,decision.TrailDistance,decision.SignalTarget,evidence.EntryWindowEndUtc,evidence.FlattenAtUtc,decision.Policy==EsDailyPolicyIds.MorningBear?decision.MorningBear!.Policy.TrailingDrawdownUsd:null){ExitPolicyVersion=decision.MorningBear?.Policy.ExitPolicyVersion},executionId,fill,fillNs,firstEligibleOrdinal,approvedDistance,verifiedAnchor,authorizationEndUtc,openingCostsUsd);
    }

    public static EsDailyPositionMonitoring Observe(EsDailyPositionMonitoring state, EsDailyMonitoringFrame frame)
    {
        Validate(state);
        var original = (frame.SourceEpoch, frame.Contract, frame.Date, frame.Ordinal, frame.EventNs, frame.Price, frame.Size,
            frame.BullExtension, frame.BullDirection, frame.BearExtension, frame.BearDirection);
        var hash = Convert.ToHexStringLower(SHA256.HashData(frame.TrendExtremeField is not null||frame.ObservationAvailableNs is not null||frame.TrendExtremeCoverage is not null
            ? MessagePackSerializer.Serialize((original,frame.SourceUnqualified,frame.TrendExtremeField,frame.ObservationAvailableNs,frame.TrendExtremeCoverage))
            : frame.SourceUnqualified? MessagePackSerializer.Serialize((original, true)) : MessagePackSerializer.Serialize(original)));
        return ObserveCore(state, frame, hash, true);
    }

    /// <summary>Ordered, immutable RAM-owner delivery. The source owner proves exactly-once
    /// sequencing, so no serialization or content hash is needed for ordinary observations.
    /// Legacy journal delivery retains its hash-based duplicate verification above.</summary>
    public static EsDailyPositionMonitoring ObserveOwned(EsDailyPositionMonitoring state, EsDailyMonitoringFrame frame)
    {
        Validate(state);
        if (frame.Ordinal == state.LastOrdinal)
            throw new InvalidDataException("ES_DAILY.MONITOR_OWNED_DUPLICATE");
        return ObserveCore(state, frame, string.Empty, false);
    }

    static EsDailyPositionMonitoring ObserveCore(EsDailyPositionMonitoring state, EsDailyMonitoringFrame frame, string hash, bool verifyDuplicate)
    {
        if (frame.Ordinal == state.LastOrdinal)
        {
            if (!verifyDuplicate || state.LastFrameHash != hash) throw new InvalidDataException("ES_DAILY.MONITOR_CONFLICTING_DUPLICATE");
            return state;
        }
        if (frame.SourceEpoch != state.SourceEpoch || frame.Contract != state.Contract || frame.Date != state.Date
            || frame.Ordinal != state.LastOrdinal + 1 || frame.EventNs < state.FillNs || frame.EventNs < state.LastNs
            || frame.Price <= 0 || frame.Price % .25m != 0 || frame.Size <= 0)
            return Protect(state, "ENTRY.PROTECTION.HANDOFF_UNVERIFIED", frame.EventNs);
        if (frame.SourceUnqualified&&!EsDailyExitPolicyVersions.IsMorningBullDual(state.ExitPolicyVersion))
            return state with
            {
                LastOrdinal = frame.Ordinal, LastNs = frame.EventNs, LastPrice = frame.Price, LastFrameHash = hash,
                ExitReason = state.ExitReason ?? "ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE",
                ExitOrdinal = state.ExitReason is null ? frame.Ordinal : state.ExitOrdinal,
                ExitNs = state.ExitReason is null ? frame.EventNs : state.ExitNs
            };
        if(EsDailyExitPolicyVersions.IsMorningBullDual(state.ExitPolicyVersion))return ObserveDual(state,frame,hash);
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
        if (state.SourceAvailabilityBasis is not null && state.SourceAvailabilityBasis!=EsDailyExitPolicyVersions.PreparedSourceAvailability)
            throw new InvalidDataException("ES_DAILY.MONITOR_SOURCE_KIND_INVALID");
        if (state.Direction != Direction(state.Policy) || state.DecisionId == Guid.Empty || state.ExecutionId == Guid.Empty
            || state.SourceEpoch == Guid.Empty || state.FillNs <= 0 || state.FillPrice <= 0 || state.TrailDistance <= 0
            || state.TrailDistance % .25m != 0 || state.LastOrdinal < 0 || state.FlattenUtc.Kind != DateTimeKind.Utc
            || state.Direction * (state.Extreme - state.FillPrice) < 0 || state.Stop != (state.MorningBullDualStop is{Activated:true,ActiveStop:{} selectedStop}?selectedStop:state.CashDrawdown is { } cash ? CashStop(state.FillPrice, cash) : state.Extreme - state.Direction * state.TrailDistance))
            throw new InvalidDataException("ES_DAILY.MONITOR_CHECKPOINT_INVALID");
        if (state.Policy == EsDailyPolicyIds.MorningBear
            ? state.CashDrawdown is not { OpeningCostsUsd: >= 0, PeakMarkedPnl: >= 0 } c
                || c.MaximumUsd!=(state.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750?1750m:2000m)
                || state.TrailDistance != c.MaximumUsd/50m || state.Target is not null
                || c.PeakMarkedPnl != Math.Max(0, (state.FillPrice - state.Extreme) * 50m - c.OpeningCostsUsd)
            : state.CashDrawdown is not null)
            throw new InvalidDataException("ES_DAILY.CASH_DRAWDOWN_CHECKPOINT_INVALID");
        ValidateSelected(state);
    }
    static decimal CashStop(decimal fill, EsDailyCashDrawdown cash)
        => fill + (cash.MaximumUsd - cash.OpeningCostsUsd - cash.PeakMarkedPnl) / 50m;
    static EsDailyPositionMonitoring Protect(EsDailyPositionMonitoring state, string reason, long ns)
        => state.ExitReason is not null ? state : state with { ExitReason = reason, ExitNs = ns };
    static int Direction(string policy) => policy switch
    { EsDailyPolicyIds.Morning => 1, EsDailyPolicyIds.MorningBear or EsDailyPolicyIds.BullFade or EsDailyPolicyIds.BearExtension => -1, _ => throw new ArgumentException("ES_DAILY.MONITOR_POLICY_UNKNOWN") };
}

