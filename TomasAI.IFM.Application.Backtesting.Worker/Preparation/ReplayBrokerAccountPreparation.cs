using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Admits real emulator checkpoint observations before the account
/// bridge is released, then refreshes only on admitted logical timer frames.
/// It creates no order, fill, cash movement or financial journal.</summary>
public sealed class ReplayBrokerAccountPreparation(EmulatorLedger ledger, BacktestingEmulatorClock emulatorClock,
    BacktestingBrokerObservationContext observations, ReplayTimeProvider clock, ReplayCausalBarrier barrier)
    : IApplicationOperationalPreparation, IDisposable
{
    readonly object sync = new();
    ITimer? timer;
    bool disposed;
    public Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("BACKTEST.ACCOUNT.PREPARATION_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (timer is not null) return Task.CompletedTask;
            var head = ledger.CommitBacktestingAccountRefresh(emulatorClock);
            observations.RequestAccountRefresh(head.Generation, head.SourceSequence);
            timer = observations.CreateAccountRefreshTimer(() => ledger.CommitBacktestingAccountRefresh(emulatorClock), TimeSpan.FromSeconds(1));
        }
        return Task.CompletedTask;
    }
    public void Dispose() { lock (sync) { disposed = true; timer?.Dispose(); timer = null; } }
}
