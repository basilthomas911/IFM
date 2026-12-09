using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class BacktestingQuoteProjectionEligibilityTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    sealed class Store : IEmulatorLedgerStore
    {
        public EmulatorLedgerCheckpoint? Value;
        public int Saves;
        public bool FailAfter;
        public Action? DuringSave;
        public EmulatorLedgerCheckpoint? Load() => Value;
        public void Save(EmulatorLedgerCheckpoint value)
        {
            Saves++; DuringSave?.Invoke(); Value = value;
            if (FailAfter) { FailAfter = false; throw new IOException("Controlled ambiguous save"); }
        }
    }
    static (ReplayTimeProvider Time, BacktestingEmulatorClock Clock, EmulatorScenario Scenario) Setup(TimeSpan? latency = null)
    {
        var time = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1));
        var clock = new BacktestingEmulatorClock(time);
        return (time, clock, clock.CreateScenario("BACKTEST", 50000, 1, TimeSpan.FromSeconds(2),
            EmulatorFuturesCashPolicies.IntradayEsVariationMargin, 25000, 0, latency ?? TimeSpan.Zero));
    }
    static FrameworkOrderRequest Order(BacktestingEmulatorClock clock, string id, bool close = false)
        => new("BACKTEST", id, Guid.NewGuid(), Guid.NewGuid(), FrameworkOrderShape.FuturesOutright, close,
            [new(Guid.NewGuid(), "ES20261218", close ? -1 : 1, null, null, null, 50)],
            close ? -7400 : 7401, close ? -7500 : 7300, close ? -7300 : 7500,
            .25m, clock.UtcNow.AddMinutes(10), "Controlled fixture approval", "contract", 1000, 1000);
    static EmulatorQuote Quote(BacktestingEmulatorClock clock, long sequence)
        => new("ES20261218", 7400, 7400.25m, 10, 10, clock.UtcNow, 1, sequence,
            clock.IsolationScope + "/Databento/GLBX.MDP3/controlled-projection-test");

    [Fact]
    public void Repeated_flat_reads_are_readonly_and_foreign_clock_is_rejected()
    {
        var f = Setup(); var store = new Store(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var hash = ledger.LedgerHash; var saves = store.Saves;
        for (var index = 0; index < 10000; index++) Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        Assert.Equal(saves, store.Saves); Assert.Equal(hash, ledger.LedgerHash);
        Assert.Throws<InvalidOperationException>(() => ledger.CanBufferBacktestingQuoteProjection(Setup().Clock));
    }

    [Fact]
    public void Working_order_and_open_position_disable_buffering_until_actual_close()
    {
        var f = Setup(); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order(f.Clock, "open")).Outcome);
        Assert.False(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        Assert.Equal(1, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, 1)));
        Assert.Single(ledger.Snapshot().Positions);
        Assert.False(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order(f.Clock, "close", true)).Outcome);
        Assert.Equal(1, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, 2)));
        Assert.Empty(ledger.Snapshot().Positions);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
    }

    [Fact]
    public void Pending_delayed_broker_intent_disables_buffering_before_an_order_exists()
    {
        var f = Setup(TimeSpan.FromSeconds(1)); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        using var frame = f.Time.EnterReplayFrame(f.Time.Identity.RunId, f.Time.WorkerGenerationId, Guid.NewGuid());
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order(f.Clock, "delayed")).Outcome);
        Assert.False(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
    }

    [Fact]
    public void Cancellation_of_a_working_unfilled_order_restores_flat_permission()
    {
        var f = Setup(); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        ledger.Place(Order(f.Clock, "cancel"));
        Assert.False(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch,
            ledger.Cancel(new("BACKTEST", "cancel", Guid.NewGuid(), 1)).Outcome);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
    }

    [Fact]
    public void Recovered_open_position_remains_ineligible_without_reusing_an_old_permission_cache()
    {
        var f = Setup(); var store = new Store(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        ledger.Place(Order(f.Clock, "open"));
        Assert.Equal(1, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, 1)));
        var restored = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.Single(restored.Snapshot().Positions);
        Assert.False(restored.CanBufferBacktestingQuoteProjection(f.Clock));
    }

    [Fact]
    public void Ambiguous_commit_disables_buffering_until_the_real_commit_is_resolved()
    {
        var f = Setup(); var store = new Store(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        var boundary = Guid.NewGuid(); store.FailAfter = true;
        Assert.Throws<IOException>(() => ledger.CheckpointOwner(boundary));
        Assert.False(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        ledger.CheckpointOwner(boundary);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
    }

    [Fact]
    public void Reentrant_read_during_a_financial_save_fails_closed_without_touching_the_store()
    {
        var f = Setup(); var store = new Store(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
        bool? observed = null;
        store.DuringSave = () => observed = ledger.CanBufferBacktestingQuoteProjection(f.Clock);
        ledger.CheckpointOwner(Guid.NewGuid());
        Assert.Equal(false, observed);
        Assert.True(ledger.CanBufferBacktestingQuoteProjection(f.Clock));
    }
}
