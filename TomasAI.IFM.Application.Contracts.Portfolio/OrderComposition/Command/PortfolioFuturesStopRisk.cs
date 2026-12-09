using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

/// <summary>Explicit versioned admission measure; original stress evidence is
/// retained separately. This does not claim the stop is a guaranteed loss cap.</summary>
[MessagePackObject]
public sealed record PortfolioFuturesStopRisk([property: Key(0)] string Basis,
    [property: Key(1)] decimal InitialTrailingStopDistance, [property: Key(2)] decimal Multiplier,
    [property: Key(3)] decimal RoundTripCommissionUsd, [property: Key(4)] decimal ExecutionAllowanceUsd,
    [property: Key(5)] decimal IncrementalLossReserveUsd, [property: Key(6)] Guid PolicyId,
    [property: Key(7)] long PolicyVersion, [property: Key(8)] string PolicyHash)
{
    public const string Version = "ES.Daily.EntryStop.v1";
    [IgnoreMember] public decimal LossCharge => decimal.Ceiling((InitialTrailingStopDistance * Multiplier
        + RoundTripCommissionUsd + ExecutionAllowanceUsd + IncrementalLossReserveUsd) * 100) / 100;
    [IgnoreMember] public bool IsValid => Basis == Version && InitialTrailingStopDistance > 0
        && InitialTrailingStopDistance % .25m == 0 && Multiplier == 50
        && RoundTripCommissionUsd is >= 0 and <= 2000 && ExecutionAllowanceUsd is >= 0 and <= 125000
        && IncrementalLossReserveUsd is >= 0 and <= 1000000 && PolicyId != Guid.Empty && PolicyVersion >= 2
        && PolicyHash is { Length: 64 } && PolicyHash.All(char.IsAsciiHexDigitLower);
}
