using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Application.Shared;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Initializes the normal market-price/VWAP/ITI consumers from the
/// already verified native suffix, with order processing still gated.</summary>
public sealed class ReplayInitialMarketPreparation(Func<ReplayEsMarketDataOwner> owner,
    Func<ReplayCausalBarrier.Work> startupFrame) : IApplicationOperationalPreparation
{
    public Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        var market = owner();
        if (market.Api.GetRuntimeStatus().ActiveValueDate != context.ValueDate)
            throw new InvalidOperationException("BACKTEST.INITIAL_MARKET.SESSION_NOT_READY");
        return market.PublishInitializationAsync(startupFrame(), token);
    }
}
