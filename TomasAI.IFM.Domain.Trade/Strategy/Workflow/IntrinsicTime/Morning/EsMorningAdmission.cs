using System.Collections.Immutable;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

public enum EsMorningNativeEvent { None, Bootstrap, DirectionChange, Extension }
public sealed record EsMorningIndicators(DateTime BarEndUtc, DateTime PublishedAtUtc,
    decimal Ema20, decimal Ema50, decimal Ema200, decimal? RawAtr);
public sealed record EsMorningAdmissionFrame(EsMorningSourceTrade Trade, EsMorningNativeEvent Event,
    int NativeDirection, decimal NativeThreshold, decimal? ProjectedTarget, EsMorningIndicators? Indicators,
    bool TradingSession = true);
public sealed record EsMorningArm(Guid DcId, long DcNs, decimal DcPrice, decimal Threshold,
    EsMorningIndicators Indicators, bool Consumed = false);
public sealed record EsMorningEntryDecision(string PolicyId, EsMorningArm Arm, EsMorningSourceTrade Crossing,
    decimal? Target, ImmutableArray<double?> Features, EsMorningRiskScore? Score, bool Accepted, string Reason);
public sealed record EsMorningAdmissionSnapshot(EsMorningCandidate Candidate, string Contract, DateOnly SessionDate,
    EsMorningSourceTrade? Last, EsMorningArm? Arm, EsMorningFeatureSnapshot? Features,
    EsMorningEntryDecision? Decision, string? ArmingRejection, EsMorningAdmissionFrame? LastFrame = null);

/// <summary>First-crossing business calculation. It never reserves capital, creates an order or invents a fill.</summary>
public sealed class EsMorningAdmission
{
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    readonly EsMorningCandidate candidate;
    readonly string contract;
    readonly DateOnly session;
    readonly EsMorningFeatures? features;
    EsMorningSourceTrade? last;
    EsMorningArm? arm;
    EsMorningEntryDecision? decision;
    string? armingRejection;
    EsMorningAdmissionFrame? lastFrame;

    public EsMorningAdmission(EsMorningCandidate candidate, string contract, DateOnly session)
        : this(new(candidate, contract, session, null, null,
            candidate == EsMorningCandidate.Bullish ? new EsMorningFeatures(contract, session).Snapshot() : null, null, null)) { }

    public EsMorningAdmission(EsMorningAdmissionSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);_ = EsMorningPolicy.Identity(state.Candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(state.Contract);
        if (state.SessionDate == default || state.Candidate == EsMorningCandidate.Bullish && state.Features is null)
            throw new InvalidDataException("ENTRY.SNAPSHOT_INVALID");
        candidate = state.Candidate;contract = state.Contract;session = state.SessionDate;
        last = state.Last;arm = state.Arm;decision = state.Decision;armingRejection = state.ArmingRejection;
        lastFrame = state.LastFrame;
        if (last is not null && lastFrame?.Trade != last) throw new InvalidDataException("ENTRY.FRAME_IDENTITY");
        features = state.Features is { } f ? new(f) : null;
        if (features is not null && (state.Features!.Contract != contract || state.Features.SessionDate != session
            || state.Features.Last != last)) throw new InvalidDataException("ENTRY.FEATURE_IDENTITY");
    }

    public EsMorningAdmissionSnapshot Snapshot() => new(candidate, contract, session, last, arm,
        features?.Snapshot(), decision, armingRejection, lastFrame);

    public EsMorningEntryDecision? Observe(EsMorningAdmissionFrame frame, EsMorningRiskModel? model, bool portfolioBusy)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var trade = frame.Trade;
        if (last == trade)
        {
            if (lastFrame != frame) throw new InvalidDataException("ENTRY.SOURCE_PAYLOAD_CONFLICT");
            return decision?.Crossing == trade ? decision : null;
        }
        if (trade.SourceId == Guid.Empty || trade.Sequence < 1 || trade.EventNs <= 0 || trade.Size <= 0
            || trade.Price <= 0 || trade.Price % .25m != 0
            || last is not null && (trade.Sequence != last.Sequence + 1 || trade.EventNs < last.EventNs))
            throw new InvalidDataException("ENTRY.SOURCE_GAP_OR_CONFLICT");
        var at = DateTime.UnixEpoch.AddTicks(trade.EventNs / 100);
        var local = TimeZoneInfo.ConvertTimeFromUtc(at, Eastern);
        if (DateOnly.FromDateTime(local) > session) throw new InvalidDataException("ENTRY.SESSION_CHANGED");
        features?.Advance(trade);last = trade;lastFrame = frame;
        var entryWindow = frame.TradingSession && DateOnly.FromDateTime(local) == session && EsMorningPolicy.EntryAllowed(at);
        if (!entryWindow)
        {
            arm = null;features?.ExpireArm();armingRejection = "ENTRY.OUTSIDE_MORNING_WINDOW";return null;
        }
        if (frame.Event is EsMorningNativeEvent.Bootstrap or EsMorningNativeEvent.DirectionChange)
        {
            arm = null;features?.ExpireArm();armingRejection = "ENTRY.DC_NOT_QUALIFIED";
            if (frame.Event == EsMorningNativeEvent.Bootstrap || frame.NativeDirection != EsMorningPolicy.Direction(candidate)) return null;
            var i = frame.Indicators;
            var aligned = i is not null && i.Ema20 > 0 && i.Ema50 > 0 && i.Ema200 > 0
                && (candidate == EsMorningCandidate.Bullish ? i.Ema20 > i.Ema50 && i.Ema50 > i.Ema200
                    : i.Ema20 < i.Ema50 && i.Ema50 < i.Ema200);
            if (!aligned || i!.BarEndUtc.Kind != DateTimeKind.Utc || i.BarEndUtc != EsMorningPolicy.AvailableBarEnd(at) || i.PublishedAtUtc.Kind != DateTimeKind.Utc
                || i.PublishedAtUtc < i.BarEndUtc || i.PublishedAtUtc > at) return null;
            if (candidate == EsMorningCandidate.Bullish && i.RawAtr is not > 0) return null;
            var threshold = EsMorningPolicy.Threshold(candidate, i.RawAtr ?? 0);
            if (Math.Abs(threshold - frame.NativeThreshold) > .0000000001m) throw new InvalidDataException("ENTRY.DETECTOR_THRESHOLD_MISMATCH");
            try { features?.Arm(); }
            catch (InvalidOperationException) { armingRejection = "ENTRY.RTH_PREFIX_UNVERIFIED";return null; }
            arm = new(trade.SourceId, trade.EventNs, trade.Price, frame.NativeThreshold, i);armingRejection = null;
            return null;
        }
        if (frame.Event == EsMorningNativeEvent.Extension && frame.NativeDirection == EsMorningPolicy.Direction(candidate))
        {
            arm = null;features?.ExpireArm();armingRejection = "ENTRY.EXTENSION_REACHED";return null;
        }
        if (arm is null || arm.Consumed || !EsMorningPolicy.Crossed(candidate, arm.DcPrice, arm.Threshold, trade.Price)) return null;
        arm = arm with { Consumed = true };
        var target = frame.ProjectedTarget;
        var x = features?.AtCrossing(arm.Threshold).ToImmutableArray() ?? [];
        EsMorningRiskScore? score = null;
        var reason = portfolioBusy ? "ENTRY.PORTFOLIO_BUSY"
            : target is null || target <= 0 || EsMorningPolicy.Direction(candidate) * (target.Value - trade.Price) <= 0
                ? "ENTRY.TARGET_INVALID" : "ENTRY.ACCEPTED";
        if (reason == "ENTRY.ACCEPTED" && candidate == EsMorningCandidate.Bullish)
        {
            if (model is null) reason = "ENTRY.MODEL_UNAVAILABLE";
            else
            {
                try { score = model.Score(x, session);reason = score.Accepted ? "ENTRY.ACCEPTED" : "ENTRY.MODEL_LARGE_LOSS"; }
                catch (InvalidOperationException) { reason = "ENTRY.MODEL_OUTSIDE_FORWARD_MONTH"; }
            }
        }
        decision = new(EsMorningPolicy.Identity(candidate), arm, trade, target, x, score, reason == "ENTRY.ACCEPTED", reason);
        return decision;
    }
}
