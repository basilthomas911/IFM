using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Morning;

public static class EsMorningEntryStateFactory
{
    public static DailyFuturesEntryState Create(EsMorningEntryDecision decision, string detectorStreamId,
        string contract, DateOnly sessionDate, DateTime flattenAtUtc, string calendarVersion)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentException.ThrowIfNullOrWhiteSpace(detectorStreamId);
        ArgumentException.ThrowIfNullOrWhiteSpace(contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(calendarVersion);
        EsMorningPolicy.RequireUtc(flattenAtUtc);
        if (!decision.Accepted || decision.Reason != "ENTRY.ACCEPTED" || decision.Target is not > 0
            || !decision.Arm.Consumed || decision.Crossing.Sequence < 1 || decision.Crossing.SourceId == Guid.Empty
            || sessionDate == default || decision.PolicyId is not (EsMorningPolicy.Bullish or EsMorningPolicy.Bearish)
            || decision.PolicyId == EsMorningPolicy.Bullish && (decision.Score is not { Accepted: true }
                || decision.Features.Length != 6 || decision.Score.RiskScore > decision.Score.Cutoff))
            throw new ArgumentException("ENTRY.ACCEPTED_CROSSING_REQUIRED");
        var i = decision.Arm.Indicators;
        var bullish = decision.PolicyId == EsMorningPolicy.Bullish;
        var dcAt = DateTime.UnixEpoch.AddTicks(decision.Arm.DcNs / 100);
        var crossingAt = DateTime.UnixEpoch.AddTicks(decision.Crossing.EventNs / 100);
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        if (!contract.StartsWith("ES", StringComparison.Ordinal) || decision.Arm.DcId == Guid.Empty
            || decision.Arm.DcNs <= 0 || decision.Crossing.EventNs < decision.Arm.DcNs
            || !EsMorningPolicy.EntryAllowed(dcAt) || !EsMorningPolicy.EntryAllowed(crossingAt)
            || DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(dcAt, eastern)) != sessionDate
            || DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(crossingAt, eastern)) != sessionDate
            || flattenAtUtc <= crossingAt || decision.Crossing.Price <= 0 || decision.Crossing.Price % .25m != 0
            || decision.Arm.DcPrice <= 0 || decision.Arm.Threshold <= 0
            || detectorStreamId != $"{contract}.{sessionDate:yyyyMMdd}.Daily.Morning.{(bullish ? "AtrFloor10" : "Fixed15")}.v1"
            || (bullish ? !(i.Ema20 > i.Ema50 && i.Ema50 > i.Ema200 && i.Ema200 > 0 && i.RawAtr > 0)
                : !(i.Ema20 > 0 && i.Ema20 < i.Ema50 && i.Ema50 < i.Ema200))
            || decision.Arm.Threshold != EsMorningPolicy.Threshold(bullish ? EsMorningCandidate.Bullish : EsMorningCandidate.Bearish, i.RawAtr ?? 0)
            || i.BarEndUtc.Kind != DateTimeKind.Utc || i.BarEndUtc != EsMorningPolicy.AvailableBarEnd(dcAt)
            || i.PublishedAtUtc.Kind != DateTimeKind.Utc || i.PublishedAtUtc < i.BarEndUtc || i.PublishedAtUtc > dcAt
            || (bullish ? 1 : -1) * (decision.Target.Value - decision.Crossing.Price) <= 0
            || !EsMorningPolicy.Crossed(bullish ? EsMorningCandidate.Bullish : EsMorningCandidate.Bearish,
                decision.Arm.DcPrice, decision.Arm.Threshold, decision.Crossing.Price)
            || bullish && (decision.Score is not { } score || !double.IsFinite(score.RiskScore) || !double.IsFinite(score.Cutoff)
                || score.RiskScore is < 0 or > 1 || score.Cutoff is <= 0 or >= 1
                || string.IsNullOrWhiteSpace(score.ModelId) || score.ModelHash.Length != 64
                || score.ModelHash.Any(c => !Uri.IsHexDigit(c)) || decision.Features.Any(x => x is { } v && !double.IsFinite(v))))
            throw new ArgumentException("ENTRY.CROSSING_EVIDENCE_INVALID");
        return new()
        {
            Policy = decision.PolicyId, DcTriggerId = decision.Arm.DcId, ContractId = contract, ValueDate = sessionDate,
            DcAtUtc = DateTime.UnixEpoch.AddTicks(decision.Arm.DcNs / 100), DcPrice = decision.Arm.DcPrice,
            Threshold = decision.Arm.Threshold, LifecycleVersion = 1,
            Morning = new()
            {
                DetectorStreamId = detectorStreamId, CrossingId = decision.Crossing.SourceId,
                CrossingOrdinal = decision.Crossing.Sequence, CrossingEventNs = decision.Crossing.EventNs,
                CrossingPrice = decision.Crossing.Price, ProjectedExtension = decision.Target.Value,
                IndicatorBarEndUtc = i.BarEndUtc, IndicatorPublishedAtUtc = i.PublishedAtUtc,
                Ema20 = i.Ema20, Ema50 = i.Ema50, Ema200 = i.Ema200, RawAtr = i.RawAtr,
                ModelId = decision.Score?.ModelId, ModelSha256 = decision.Score?.ModelHash,
                RiskScore = decision.Score?.RiskScore, RiskCutoff = decision.Score?.Cutoff,
                Features = decision.Features.ToArray(), FlattenAtUtc = flattenAtUtc, CalendarVersion = calendarVersion
            }
        };
    }
}
