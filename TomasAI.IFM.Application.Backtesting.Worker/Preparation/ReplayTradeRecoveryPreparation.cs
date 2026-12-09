using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Application.Shared;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Uses the normal persisted-intent restoration after feed start,
/// under the application's startup frame rather than a detached physical timer.</summary>
public sealed class ReplayTradeRecoveryPreparation(TradeFeedRecoveryStartupService recovery,
    ReplayTimeProvider clock, ReplayCausalBarrier barrier) : IApplicationOperationalPreparation
{
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("BACKTEST.RECOVERY.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        await recovery.RestoreSessionAsync(context.ValueDate, token).ConfigureAwait(false);
        if (recovery.Current is not { Restored: true } current || current.ValueDate != context.ValueDate)
            throw new InvalidOperationException("BACKTEST.RECOVERY.SESSION_NOT_RESTORED");
    }
}
