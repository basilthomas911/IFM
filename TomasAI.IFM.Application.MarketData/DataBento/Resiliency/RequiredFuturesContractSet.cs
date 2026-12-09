using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.MarketData.Databento.Resiliency;

/// <summary>The selected application scope, independent of feed health. The
/// restricted historical ES scope cannot replace the ordinary live requirement.</summary>
public sealed class RequiredFuturesContractSet
{
    public static RequiredFuturesContractSet EsAndVx { get; } = new(false);
    public static RequiredFuturesContractSet ReplayEsDaily { get; } = new(true);
    readonly bool esOnly;
    public bool IsReplayEsDaily => esOnly;
    RequiredFuturesContractSet(bool esOnly) => this.esOnly = esOnly;

    public void Require(IReadOnlyList<FuturesContractV3ReadModel> contracts, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(contracts); ArgumentNullException.ThrowIfNull(clock);
        if (esOnly && clock is not IMessageFrameClockIdentity)
            throw new InvalidOperationException("REPLAY.CONTRACT_SCOPE.REQUIRES_FRAME_CLOCK");
        if (contracts.Count(c => StringComparer.OrdinalIgnoreCase.Equals(c.Symbol, "ES")) != 1
            || contracts.Count(c => StringComparer.OrdinalIgnoreCase.Equals(c.Symbol, "VX")) != (esOnly ? 0 : 2)
            || esOnly && contracts.Count != 1)
            throw new InvalidOperationException(esOnly
                ? "The ES/Daily replay contract set must contain exactly one qualified ES contract."
                : "The current-contract set must contain exactly one quarterly ES plus current-month and next-month VX.");
    }
}
