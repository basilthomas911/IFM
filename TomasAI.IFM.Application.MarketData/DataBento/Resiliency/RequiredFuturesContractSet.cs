using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.MarketData.Databento.Resiliency;

/// <summary>The selected application scope, independent of feed health. Explicit
/// live ES-only admission is distinct from the frame-clock-only replay scope.</summary>
public sealed class RequiredFuturesContractSet
{
    public static RequiredFuturesContractSet EsAndVx { get; } = new(false, false);
    public static RequiredFuturesContractSet LiveEsOnly { get; } = new(true, false);
    public static RequiredFuturesContractSet ReplayEsDaily { get; } = new(true, true);
    readonly bool esOnly;
    public bool IsEsOnly => esOnly;
    public bool IsReplayEsDaily { get; }
    RequiredFuturesContractSet(bool esOnly, bool replay) { this.esOnly=esOnly; IsReplayEsDaily=replay; }

    public void Require(IReadOnlyList<FuturesContractV3ReadModel> contracts, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(contracts); ArgumentNullException.ThrowIfNull(clock);
        if (IsReplayEsDaily && clock is not IMessageFrameClockIdentity)
            throw new InvalidOperationException("REPLAY.CONTRACT_SCOPE.REQUIRES_FRAME_CLOCK");
        if (contracts.Count(c => StringComparer.OrdinalIgnoreCase.Equals(c.Symbol, "ES")) != 1
            || contracts.Count(c => StringComparer.OrdinalIgnoreCase.Equals(c.Symbol, "VX")) != (esOnly ? 0 : 2)
            || esOnly && contracts.Count != 1)
            throw new InvalidOperationException(esOnly
                ? IsReplayEsDaily ? "The ES/Daily replay contract set must contain exactly one qualified ES contract."
                    : "The live ES-only contract set must contain exactly one qualified ES contract."
                : "The current-contract set must contain exactly one quarterly ES plus current-month and next-month VX.");
    }
}
