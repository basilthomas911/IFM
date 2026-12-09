using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Bind the existing owning contexts, not independently registered
/// read-interface aliases. Construction performs no queries or reconciliation.</summary>
public static class ReplayFinancialReconciliationComposition
{
    public static ReplayFinancialReconciliation Create(IServiceProvider provider, EmulatorLedger ledger,
        IEmulatorLedgerStore store, ReplayTimeProvider clock)
    {
        var contexts = provider.GetRequiredService<IDbContextFactory>();
        var portfolio = contexts.PortfolioDb ?? throw Missing("PortfolioDb");
        var trades = contexts.TradeDb ?? throw Missing("TradeDb");
        var events = contexts.ActorEventSourceDb ?? throw Missing("ActorEventSourceDb");
        return ActivatorUtilities.CreateInstance<ReplayFinancialReconciliation>(provider,
            provider.GetRequiredService<IFinancialQueryStore>(), portfolio, trades, ledger, store, clock, events);
    }
    static InvalidOperationException Missing(string owner) => new("BACKTEST.RECONCILIATION.OWNING_CONTEXT_MISSING:" + owner);
}
