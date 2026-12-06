using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;

public static class EsMorningObservationCapture
{
    public static EsMorningFrozenObservation Capture(FuturesMarketPriceUpdatedRealtimeEvent source, FuturesEmaSignalReadModel? ema)
    {
        ArgumentNullException.ThrowIfNull(source);
        var trade = source.Price.Trade ?? throw new InvalidDataException("MORNING.ORIGINAL_TRADE_REQUIRED");
        var original = source.SourceTrade;
        var state = new EsMorningFrozenObservation { SourceId = source.Id, Size = trade.LastSize,
            EventTimestampNanoseconds = original?.TradeData.EventTimestampNanoseconds ?? 0 };
        if (original is null) return state with { UnavailableReason = "MORNING.NANOSECOND_SOURCE_UNAVAILABLE" };
        var raw = original.TradeData;
        if (source.Id == Guid.Empty || raw.EventTimestampNanoseconds <= 0 || raw.Price != trade.LastPrice
            || raw.Size != trade.LastSize || raw.SourceSequence != trade.SourceSequence
            || DateTime.UnixEpoch.AddTicks(raw.EventTimestampNanoseconds / 100) != trade.EventTimestamp.UtcDateTime)
            throw new InvalidDataException("MORNING.ORIGINAL_SOURCE_CONFLICT");
        if (ema is not { IsWarm: true, IsProvisional: false, Ema20: > 0, Ema50: > 0, Ema200: > 0, Metadata.IsValid: true }
            || ema.Metadata.ContractId != source.Price.ContractId || ema.Metadata.TimeFrame != TimeFrameType.FiveMinutes
            || ema.Metadata.ObservationId.Value == Guid.Empty)
            return state with { UnavailableReason = "MORNING.COMPLETED_EMA_UNAVAILABLE" };
        var observed = ema.Metadata.MarketDataAsOfUtc.UtcDateTime;
        var barEnd = new DateTime(observed.Ticks - observed.Ticks % TimeSpan.FromMinutes(5).Ticks, DateTimeKind.Utc).AddMinutes(5);
        var at = trade.EventTimestamp.UtcDateTime;
        var expectedTicks = at.AddSeconds(-1).Ticks;
        var expected = new DateTime(expectedTicks - expectedTicks % TimeSpan.FromMinutes(5).Ticks, DateTimeKind.Utc);
        var published = ema.Metadata.CalculatedAtUtc.UtcDateTime;
        if (barEnd != expected || published < barEnd || published > at)
            return state with { UnavailableReason = "MORNING.COMPLETED_EMA_NOT_CAUSAL" };
        return state with { Ema20 = ema.Ema20, Ema50 = ema.Ema50, Ema200 = ema.Ema200,
            EmaBarEndUtc = barEnd, EmaPublishedAtUtc = published, EmaObservationId = ema.Metadata.ObservationId.Value };
    }
}
