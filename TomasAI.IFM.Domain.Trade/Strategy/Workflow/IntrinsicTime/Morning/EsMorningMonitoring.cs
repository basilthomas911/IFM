using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

public sealed record EsMorningMonitoringFrame(EsMorningSourceTrade Trade, string ContractId, DateOnly SessionDate,
    bool IsExtension = false, int ExtensionDirection = 0, string? ExtensionStreamId = null);

/// <summary>Ordered fill-anchored calculation, shared by catch-up and subsequent market observations.</summary>
public static class EsMorningMonitoring
{
    public static EsMorningPositionMonitoring Start(DailyFuturesEntryState entry, Guid executionId, decimal fill,
        long fillEventNs, long firstEligibleOrdinal, decimal approvedDistance, bool verifiedAnchor, DateTime authorizationValidUntilUtc)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var evidence = entry.Morning ?? throw new ArgumentException("ENTRY.MORNING_EVIDENCE_REQUIRED");
        var candidate = Candidate(entry.Policy);
        if (executionId == Guid.Empty || fill <= 0 || fill % EsMorningPolicy.Tick != 0 || fillEventNs <= 0
            || firstEligibleOrdinal < 1 || approvedDistance <= 0 || entry.Threshold <= 0
            || string.IsNullOrWhiteSpace(evidence.DetectorStreamId) || string.IsNullOrWhiteSpace(entry.ContractId)
            || entry.ValueDate == default || evidence.FlattenAtUtc.Kind != DateTimeKind.Utc
            || authorizationValidUntilUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("ENTRY.FILL_EVIDENCE_INVALID");
        var at = DateTime.UnixEpoch.AddTicks(fillEventNs / 100);
        var sign = EsMorningPolicy.Direction(candidate);
        string? protection = !verifiedAnchor ? "ENTRY.PROTECTION.HANDOFF_UNVERIFIED"
            : !EsMorningPolicy.EntryAllowed(at) || at >= evidence.FlattenAtUtc || at >= authorizationValidUntilUtc
                || DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(at, TimeZoneInfo.FindSystemTimeZoneById("America/New_York"))) != entry.ValueDate
                ? "ENTRY.PROTECTION.LATE_FILL"
            : sign * (evidence.ProjectedExtension - fill) <= 0 ? "ENTRY.PROTECTION.TARGET_PASSED" : null;
        // An actual fill must be retained even when no valid stop can be constructed.
        var distance = sign * (evidence.ProjectedExtension - fill) > 0
            ? EsMorningPolicy.TrailDistance(candidate, entry.Threshold, fill, evidence.ProjectedExtension) : 0;
        if (protection is null && distance > approvedDistance) protection = "ENTRY.PROTECTION.RISK_EXCEEDED";
        return new()
        {
            PolicyId = entry.Policy, DetectorStreamId = evidence.DetectorStreamId, ContractId = entry.ContractId,
            SessionDate = entry.ValueDate, Direction = sign, FirstExecutionId = executionId, FillEventNs = fillEventNs,
            FirstFillPrice = fill, TrailDistance = distance, ExtremePrice = fill, StopPrice = fill - sign * distance,
            LastOrdinal = firstEligibleOrdinal - 1, FlattenAtUtc = evidence.FlattenAtUtc, SourceVerified = verifiedAnchor,
            ExitReason = protection, ExitEventNs = protection is null ? null : fillEventNs
        };
    }

    public static EsMorningPositionMonitoring Observe(EsMorningPositionMonitoring state, EsMorningMonitoringFrame frame)
    {
        ArgumentNullException.ThrowIfNull(state);ArgumentNullException.ThrowIfNull(frame);
        Validate(state);
        var t = frame.Trade;
        var samePayload = state.LastSourceId == t.SourceId && state.LastEventNs == t.EventNs
            && state.LastSourcePrice == t.Price && state.LastSourceSize == t.Size && state.LastWasExtension == frame.IsExtension
            && state.LastExtensionDirection == frame.ExtensionDirection && state.LastExtensionStreamId == frame.ExtensionStreamId;
        if (state.LastOrdinal == t.Sequence)
        {
            if (!samePayload) throw new InvalidDataException("MONITOR.SOURCE_PAYLOAD_CONFLICT");
            return state;
        }
        if (frame.ContractId != state.ContractId || frame.SessionDate != state.SessionDate || t.SourceId == Guid.Empty
            || t.Price <= 0 || t.Price % .25m != 0 || t.Size <= 0 || t.EventNs < state.FillEventNs
            || t.EventNs < state.LastEventNs || t.Sequence != state.LastOrdinal + 1)
            return Protect(state, "ENTRY.PROTECTION.HANDOFF_UNVERIFIED", t.EventNs);
        var extreme = state.Direction > 0 ? Math.Max(state.ExtremePrice, t.Price) : Math.Min(state.ExtremePrice, t.Price);
        var proposedStop = extreme - state.Direction * state.TrailDistance;
        var stop = state.Direction > 0 ? Math.Max(state.StopPrice, proposedStop) : Math.Min(state.StopPrice, proposedStop);
        var reason = state.ExitReason;
        if (reason is null)
        {
            reason = state.Direction * (t.Price - stop) <= 0 ? "PLAN.FUTURES.TRAILING_STOP"
                : frame.IsExtension && frame.ExtensionStreamId == state.DetectorStreamId && frame.ExtensionDirection == state.Direction
                    ? "PLAN.MORNING.NATIVE_EXTENSION"
                : t.EventNs / 100 >= state.FlattenAtUtc.Ticks - DateTime.UnixEpoch.Ticks ? "PLAN.MORNING.SESSION_FLATTEN" : null;
        }
        return state with
        {
            ExtremePrice = state.ExitReason is null ? extreme : state.ExtremePrice,
            StopPrice = state.ExitReason is null ? stop : state.StopPrice,
            LastOrdinal = t.Sequence, LastEventNs = t.EventNs, LastSourceId = t.SourceId, LastSourcePrice = t.Price,
            LastSourceSize = t.Size,
            LastWasExtension = frame.IsExtension, LastExtensionDirection = frame.ExtensionDirection,
            LastExtensionStreamId = frame.ExtensionStreamId,
            ExitReason = reason, ExitOrdinal = state.ExitReason is null && reason is not null ? t.Sequence : state.ExitOrdinal,
            ExitEventNs = state.ExitReason is null && reason is not null ? t.EventNs : state.ExitEventNs
        };
    }

    public static EsMorningPositionMonitoring OnClock(EsMorningPositionMonitoring state, DateTime nowUtc)
    {
        Validate(state);EsMorningPolicy.RequireUtc(nowUtc);
        return state.ExitReason is null && nowUtc >= state.FlattenAtUtc
            ? Protect(state, "PLAN.MORNING.SESSION_FLATTEN", checked((nowUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100)) : state;
    }

    public static void Validate(EsMorningPositionMonitoring state)
    {
        var candidate = Candidate(state.PolicyId);
        if (state.Direction != EsMorningPolicy.Direction(candidate) || state.FirstExecutionId == Guid.Empty
            || state.FirstFillPrice <= 0 || state.ExtremePrice <= 0 || state.FillEventNs <= 0 || state.LastOrdinal < 0
            || state.FlattenAtUtc.Kind != DateTimeKind.Utc || state.TrailDistance < 0
            || state.ExitReason is null && (!state.SourceVerified || state.TrailDistance == 0)
            || string.IsNullOrWhiteSpace(state.DetectorStreamId) || string.IsNullOrWhiteSpace(state.ContractId))
            throw new InvalidDataException("MONITOR.CHECKPOINT_INVALID");
    }

    public static bool MatchesPosition(StrategyPositionSnapshot position)
    {
        if (position.DailyFuturesEntry is not { Morning: { } evidence } entry || position.MorningMonitoring is not { } state
            || position.Legs.Length != 1 || state.PolicyId != entry.Policy || state.ContractId != entry.ContractId
            || state.DetectorStreamId != evidence.DetectorStreamId || state.SessionDate != entry.ValueDate
            || state.Direction != Math.Sign(position.Legs[0].SignedQuantity) || state.FlattenAtUtc != evidence.FlattenAtUtc)
            return false;
        try { Validate(state);return true; }
        catch (InvalidDataException) { return false; }
        catch (ArgumentException) { return false; }
    }

    static EsMorningPositionMonitoring Protect(EsMorningPositionMonitoring state, string reason, long eventNs)
        => state.ExitReason is not null ? state : state with { ExitReason = reason, ExitEventNs = eventNs, SourceVerified = reason != "ENTRY.PROTECTION.HANDOFF_UNVERIFIED" && state.SourceVerified };

    static EsMorningCandidate Candidate(string policy) => policy switch
    {
        EsMorningPolicy.Bullish => EsMorningCandidate.Bullish,
        EsMorningPolicy.Bearish => EsMorningCandidate.Bearish,
        _ => throw new ArgumentException("ENTRY.POLICY_UNKNOWN", nameof(policy))
    };
}
