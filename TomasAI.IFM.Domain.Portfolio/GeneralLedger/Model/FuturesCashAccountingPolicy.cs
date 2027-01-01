using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

/// <summary>Explicit host-selected new-run cash semantics. Absence preserves
/// legacy principal settlements and all original financial history. This is an
/// intraday ES simulation policy, not a live broker or overnight MTM model.</summary>
public sealed record FuturesCashAccountingPolicy(string Version)
{
    public const string LegacyPrincipal = "LegacyPrincipal.v1";
    public const string IntradayEsVariationMargin = "IntradayEsVariationMargin.v1";

    public bool UsesVariation(TradeOrderDefinition order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Version == LegacyPrincipal) return false;
        if (Version != IntradayEsVariationMargin) throw new InvalidOperationException("Unknown futures cash accounting policy.");
        if (order.Components.Any(component => component.StrategyKind != TradeStrategyKind.FuturesOutright)) return false;
        if (order.BrokerEnvironment != BrokerEnvironment.Emulator || order.Components.Length != 1
            || order.Components[0].Legs.Length != 1 || order.Components[0].Legs.Any(leg => (Math.Abs((long)leg.SignedQuantity) is <1 or >15) || leg.CashMultiplier != 50
                || leg.AssetFamily != TradeAssetFamily.Futures || !leg.ContractId.StartsWith("ES", StringComparison.Ordinal)))
            throw new InvalidOperationException("Intraday futures cash accounting requires an exact ES emulator outright.");
        return true;
    }
}
