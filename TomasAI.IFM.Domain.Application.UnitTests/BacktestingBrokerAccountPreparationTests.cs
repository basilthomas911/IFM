using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingBrokerAccountPreparationTests
{
    [Fact]
    public async Task InitialAccountAndLogicalRefreshUseRealCheckpointHeadsAndRetainWorkUntilPublication()
    {
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(at, new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        registry.RequireFrames();
        var emulatorClock = new BacktestingEmulatorClock(clock);
        using var observations = new BacktestingBrokerObservationContext(clock, registry, "BACKTEST");
        var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(emulatorClock.CreateScenario("BACKTEST", 50_000, 1, TimeSpan.FromSeconds(2)), emulatorClock, store, observations);
        using var preparation = new ReplayBrokerAccountPreparation(ledger, emulatorClock, observations, clock, barrier);
        var context = new ApplicationStartupContext(new(2026, 11, 4), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => preparation.PrepareAsync(context, default));
        Assert.Null(store.Load());
        var first = barrier.BeginFrame(clock.Identity, 1);
        long firstHead;
        using (registry.EnterRoot(first))
        {
            await preparation.PrepareAsync(context, default);
            firstHead = ledger.Snapshot().SourceSequence;
            Assert.NotNull(store.Load());
            await preparation.PrepareAsync(context, default);
            Assert.Equal(firstHead, ledger.Snapshot().SourceSequence);
        }
        first.CompleteAfterDurableEffectsRegistered();
        Assert.True(barrier.OutstandingCount > 0);
        using (observations.EnterAccountSnapshot(ledger.Snapshot().Generation, firstHead))
            Assert.Equal(first.FrameId, clock.ReplayFrameId);
        observations.ConfirmAccountSnapshotPublished(ledger.Snapshot().Generation, firstHead);
        Assert.Equal(0, barrier.OutstandingCount);
        clock.AdvanceClockTo(at.AddSeconds(1));
        var second = barrier.BeginFrame(clock.Identity, 2);
        using (registry.EnterRoot(second)) clock.DispatchDueTimers();
        second.CompleteAfterDurableEffectsRegistered();
        var refreshed = ledger.Snapshot();
        Assert.True(refreshed.SourceSequence > firstHead);
        Assert.True(barrier.OutstandingCount > 0);
        observations.ConfirmAccountSnapshotPublished(refreshed.Generation, refreshed.SourceSequence);
        Assert.Equal(0, barrier.OutstandingCount);
        Assert.Equal(50_000, refreshed.CashBalance); Assert.Empty(refreshed.Positions);
        preparation.Dispose(); Assert.Null(clock.NextTimerUtc);
    }
}
