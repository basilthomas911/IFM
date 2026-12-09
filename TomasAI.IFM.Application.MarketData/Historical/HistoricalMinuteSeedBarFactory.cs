using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.MarketData.Historical;

/// <summary>Shared projection of qualified original minute OHLCV into a completed
/// indicator window. Acquisition, missing-minute policy and validation belong to
/// the caller. OHLCV supplies neither trade counts nor exact price-volume sums.</summary>
public static class HistoricalMinuteSeedBarFactory
{
    public static FuturesTradeSessionBarReadModel Create(string contractId, TimeFrameType timeFrame,
        MarketSessionBounds window, DateTimeOffset cutoff, IReadOnlyList<HistoricalProviderRecord> records,
        bool allowQuietMinutes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractId); ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0 || window.StartUtc >= window.EndUtc || window.EndUtc > cutoff
            || records.Any(r => r.Kind != HistoricalProviderRecordKind.Ohlcv || r.EventTimestampUtc < window.StartUtc
                || r.EventTimestampUtc >= window.EndUtc)
            || records.Zip(records.Skip(1)).Any(pair => pair.First.EventTimestampUtc >= pair.Second.EventTimestampUtc))
            throw new InvalidDataException("INDICATOR.MINUTE_SEED_WINDOW_INVALID");
        var series = MarketSeriesIdentity.ForContract(contractId);
        return new()
        {
            MarketSeriesIdentity = series,
            ObservationId = FuturesTradeSessionBarId.Create(series, timeFrame, window.EndUtc, 0),
            ContractId = contractId, ValueDate = window.ValueDate, TimeFrame = timeFrame,
            IntervalStartUtc = window.StartUtc, IntervalEndUtc = window.EndUtc,
            Open = records[0].Open, High = records.Max(record => record.High), Low = records.Min(record => record.Low),
            Close = records[^1].CloseOrPrice, Volume = records.Sum(record => (decimal)record.VolumeOrSize),
            FirstMarketEventUtc = allowQuietMinutes ? records[0].EventTimestampUtc : window.StartUtc,
            LastMarketEventUtc = allowQuietMinutes ? records[^1].EventTimestampUtc : window.EndUtc.AddMinutes(-1),
            CalculatedAtUtc = cutoff, IsComplete = true, IsValid = true,
            CalculationVersion = "databento-historical-minute-seed-v1",
            CalculationMethod = MarketSignalCalculationMethod.NormalizedHistoricalAggregate
        };
    }
}
