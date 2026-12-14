using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;

/// <summary>Freezes the latest common published cohort; independent indicator delivery cannot mix two bars or change original replay inputs.</summary>
public sealed class EsDailyCausalInputCapture
{
    readonly Dictionary<(string Contract, DateOnly Date), EsDailyFrozenInputs> common = [];
    public EsDailyFrozenInputs? Capture(string contract, DateOnly date, DateTime at, EsMorningFrozenObservation original,
        FuturesEmaSignalReadModel? ema, FuturesAtrSignalReadModel? atr)
    {
        if (ema is { IsWarm: true, IsProvisional: false, Ema20: > 0, Ema50: > 0, Ema200: > 0, Metadata.IsValid: true }
            && atr is { IsWarm: true, PeriodLength: 14, TimePeriod: TimeFrameType.FiveMinutes, AtrValue: > 0, Metadata.IsValid: true }
            && double.IsFinite(atr.AtrValue) && ema.Metadata.ContractId == contract && ema.Metadata.TimeFrame == TimeFrameType.FiveMinutes
            && atr.ContractId == contract && ema.Metadata.ObservationId.Value != Guid.Empty && SameBarCandidate(ema, atr)
            && ema.Metadata.CalculatedAtUtc.UtcDateTime <= at && atr.Metadata.CalculatedAtUtc.UtcDateTime <= at)
        {
            var observed = ema.Metadata.MarketDataAsOfUtc.UtcDateTime;
            var end = new DateTime(observed.Ticks - observed.Ticks % TimeSpan.FromMinutes(5).Ticks, DateTimeKind.Utc).AddMinutes(5);
            if (end <= at && ema.Metadata.CalculatedAtUtc.UtcDateTime >= end && atr.Metadata.CalculatedAtUtc.UtcDateTime >= end)
            {
                common[(contract, date)] = new(original with { Ema20 = ema.Ema20, Ema50 = ema.Ema50, Ema200 = ema.Ema200,
                    EmaBarEndUtc = end, EmaPublishedAtUtc = ema.Metadata.CalculatedAtUtc.UtcDateTime,
                    EmaObservationId = ema.Metadata.ObservationId.Value, UnavailableReason = null },
                    new(contract, atr.AtrValue, atr.Metadata.MarketDataAsOfUtc.UtcDateTime, atr.Metadata.CalculatedAtUtc.UtcDateTime, atr.Metadata.SourceSequence), atr.ValueDate);
            }
        }
        while (common.Count > 8) common.Remove(common.Keys.OrderBy(key => key.Date).First());
        if (!common.TryGetValue((contract, date), out var previous) || previous.Observation.EmaPublishedAtUtc > at
            || previous.Atr.CalculatedAtUtc > at) return null;
        var observation = previous.Observation with { SourceId = original.SourceId, EventTimestampNanoseconds = original.EventTimestampNanoseconds,
            Size = original.Size, ContractVerified = original.ContractVerified, TradeUsable = original.TradeUsable };
        return previous with { Observation = observation };
    }

    // Continuous and contract observations deliberately use different UUID namespaces.
    // This freezes a candidate only; admission still proves the original underlying
    // bars from committed EMA/ATR facts and the ATR command audit before any entry.
    static bool SameBarCandidate(FuturesEmaSignalReadModel ema, FuturesAtrSignalReadModel atr)
        => ema.Metadata.ObservationId == atr.Metadata!.ObservationId
            || ema.Metadata.MarketSeriesIdentity == MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1))
                && atr.Metadata.MarketSeriesIdentity == MarketSeriesIdentity.ForContract(atr.ContractId)
                && ema.Metadata.SourceSequence == atr.Metadata.SourceSequence
                && ema.Metadata.MarketDataAsOfUtc == atr.Metadata.MarketDataAsOfUtc
                && ema.Price == atr.FuturesPrice;
}
