using MessagePack;

namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared;

/// <summary>Original common completed-bar EMA/ATR cohort for the three ES/Daily policies, independent of legacy morning admission.</summary>
[MessagePackObject]
public sealed record EsDailyFrozenInputs([property: Key(0)] EsMorningFrozenObservation Observation,
    [property: Key(1)] DailyItiAtrThreshold Atr, [property: Key(2)] DateOnly AtrValueDate = default);
