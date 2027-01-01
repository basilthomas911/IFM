namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

public sealed record EsDailyCohortAssessment(bool Usable, string Reason, long ExpectedBarEndNs);
/// <summary>Snapshot-only TIM-02 policy. Producer times remain unchanged; the owning operator calls this, never capture.</summary>
public static class EsDailyCompletedCohortPolicy
{
    public const string Version = "ES.Daily.CompletedFiveMinute.BoundedClockSkew.v1";
    public const long IntervalNs = 300_000_000_000;
    public const long BoundaryAllowanceNs = 1_000_000_000;
    public static EsDailyCohortAssessment Assess(long referenceEventNs, long knowledgeCutNs, long barEndNs,
        long publishedNs, long actualAvailableNs, long configuredFutureClockSkewNs, long? actualCalculatedNs = null)
    {
        if (configuredFutureClockSkewNs < 0) throw new ArgumentOutOfRangeException(nameof(configuredFutureClockSkewNs));
        var expected = referenceEventNs / IntervalNs * IntervalNs;
        if (referenceEventNs <= 0 || knowledgeCutNs <= 0 || barEndNs <= 0 || publishedNs <= 0 || actualAvailableNs <= 0)
            return new(false, "CohortReceiptUnavailable", expected);
        var earliest = (referenceEventNs - BoundaryAllowanceNs) / IntervalNs * IntervalNs;
        if (barEndNs > expected || barEndNs < earliest || barEndNs % IntervalNs != 0)
            return new(false, "CompletedFiveMinuteCohortUnavailable", expected);
        if (actualAvailableNs > knowledgeCutNs)
            return new(false, "CohortNotAvailableAtKnowledgeCut", expected);
        bool OutsideClockContract(long time) => (decimal)time < (decimal)barEndNs - configuredFutureClockSkewNs ||
            (decimal)time > (decimal)referenceEventNs + configuredFutureClockSkewNs;
        if (OutsideClockContract(publishedNs) || actualCalculatedNs is { } calculated && OutsideClockContract(calculated))
            return new(false, "ProducerTimestampOutsideConfiguredClockSkew", expected);
        return new(true, "CompletedCohortAvailableWithinConfiguredClockContract", expected);
    }
}

/// <summary>Exact signed-debit rounding order used by OrderComposer: floor with raw-price tick, then floor again with first-limit tick.</summary>
public static class EsDailyCompositionRoundingPolicy
{
    public const string Version = "ES.Daily.OrderComposer.FloorTwice.v1";
    public static decimal FloorTwice(decimal rawSignedDebit, Func<decimal, decimal> tickAtPrice)
    {
        ArgumentNullException.ThrowIfNull(tickAtPrice);
        var tick = tickAtPrice(rawSignedDebit);
        if (tick <= 0) throw new ArgumentOutOfRangeException(nameof(tickAtPrice));
        var first = decimal.Floor(rawSignedDebit / tick) * tick;
        tick = tickAtPrice(first);
        if (tick <= 0) throw new ArgumentOutOfRangeException(nameof(tickAtPrice));
        return decimal.Floor(first / tick) * tick;
    }
}
