using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>DC cohort evidence retains its original timestamps; it is never relabelled as a live EMA observation.</summary>
public static class EsDailyFrozenRegime
{
    public const string ReasonCode = "RD.ES_DAILY.FROZEN_DC_COHORT";

    public static bool Matches(EsDailyEntryEvidence evidence, RegimeDiscoveryResult result)
    {
        var indicators = evidence.Decision.DcIndicators;
        var expected = Snapshot(evidence, result.ProducedAtUtc);
        var direction = indicators.Ema20 > indicators.Ema50 && indicators.Ema50 > indicators.Ema200 ? RegimeDirection.Up
            : indicators.Ema20 < indicators.Ema50 && indicators.Ema50 < indicators.Ema200 ? RegimeDirection.Down : RegimeDirection.Neutral;
        return EmaStackRegimePolicy.Applies(result) && result.SignalSnapshotId == evidence.Decision.Id
            && result.MarketDataAsOfUtc == expected.MarketDataAsOfUtc && result.TargetHorizon == TimeFrameType.Daily
            && result.Decision.IsComplete && result.Decision.Direction == direction
            && result.SupportingEvidence.Length == 3 && expected.Observations.All(observation =>
                result.SupportingEvidence.Any(value => value.EvidenceId == observation.Metric.ToString()
                    && value.Value == observation.Value && value.MarketDataAsOfUtc == observation.MarketDataAsOfUtc
                    && value.SignalIdentity == observation.SignalIdentity));
    }

    public static RegimeDiscoveryMarketSignalSnapshot Snapshot(EsDailyEntryEvidence evidence, DateTime capturedAtUtc)
    {
        var indicators = evidence.Decision.DcIndicators;
        var observed = DateTime.UnixEpoch.AddTicks(indicators.BarEndNs / 100);
        var published = DateTime.UnixEpoch.AddTicks(indicators.PublishedNs / 100);
        var dcAt = DateTime.UnixEpoch.AddTicks(evidence.Decision.DcNs / 100);
        if (capturedAtUtc.Kind != DateTimeKind.Utc || indicators.EmaEventLogId <= 0 || observed > dcAt || published > dcAt
            || dcAt > capturedAtUtc || indicators.Ema20 <= 0 || indicators.Ema50 <= 0 || indicators.Ema200 <= 0)
            throw new ArgumentException("ES_DAILY.FROZEN_COHORT_INVALID");
        var series = MarketSeriesIdentity.ForContract(evidence.SessionId.Contract);
        var key = new MarketAnalyticsSignalKey(series, MarketAnalyticsSignalKind.Ema, TimeFrameType.FiveMinutes, EmaStackRegimePolicy.Version);
        var metrics = new[] { (RegimeDiscoverySignalMetric.Ema20, indicators.Ema20),
            (RegimeDiscoverySignalMetric.Ema50, indicators.Ema50), (RegimeDiscoverySignalMetric.Ema200, indicators.Ema200) };
        return new()
        {
            SnapshotId = evidence.Decision.Id, CacheRevision = evidence.DecisionEventLogId, MarketSeriesIdentity = series,
            TargetHorizon = TimeFrameType.Daily, CapturedAtUtc = capturedAtUtc, MarketDataAsOfUtc = observed,
            Observations = metrics.Select(value => new RegimeDiscoverySignalObservation
            {
                Metric = value.Item1, Value = (decimal)value.Item2, SignalKey = key, MarketDataAsOfUtc = observed,
                CalculatedAtUtc = published, SourceSequence = indicators.EmaEventLogId, SchemaVersion = 1,
                CalculationVersion = EmaStackRegimePolicy.Version, IsWarm = true, IsValid = true,
                Availability = RegimeDiscoverySignalAvailability.Available, FreshnessFactor = 1,
                SignalIdentity = $"{ReasonCode}/{evidence.DecisionEventLogId}/{indicators.EmaEventLogId}"
            }).ToArray()
        };
    }
}
