using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;

/// <summary>Sealed position facts remain publishable but never start live monitoring or exit decisions.</summary>
public static class PositionPlanRouting
{
    public static bool TryGetValueDate(StrategyPositionSnapshot position, out DateOnly valueDate)
    {
        valueDate = default;
        if (!position.IsOpen || position.Phase is StrategyPositionPhase.EndOfDay or StrategyPositionPhase.Close) return false;
        if (position.AsOfUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Position monitoring requires a UTC market observation.", nameof(position));
        // Session close, maintenance, weekends and holiday closure are ordinary
        // lifecycle states. Do not fabricate a UTC-calendar trading date there.
        return FuturesTradingValueDate.TryGet(new DateTimeOffset(position.AsOfUtc), out valueDate);
    }
}
