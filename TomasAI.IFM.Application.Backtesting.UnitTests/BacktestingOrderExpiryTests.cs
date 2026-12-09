using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class BacktestingOrderExpiryTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static (ReplayTimeProvider Time, BacktestingEmulatorClock Clock, EmulatorScenario Scenario) Setup()
    {
        var time = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1));
        var clock = new BacktestingEmulatorClock(time);
        return (time, clock, clock.CreateScenario("BACKTEST", 100000, 1, TimeSpan.FromSeconds(2),
            EmulatorFuturesCashPolicies.IntradayEsVariationMargin, 25000));
    }
    static FrameworkOrderRequest Order(BacktestingEmulatorClock clock, int units = 1) =>
        new("BACKTEST", "opening", Guid.NewGuid(), Guid.NewGuid(), FrameworkOrderShape.FuturesOutright, false,
            [new(Guid.NewGuid(), "ES20261218", units, null, null, null, 50)], 7401, 7300, 7500,
            .25m, clock.UtcNow.AddSeconds(1), "explicit controlled approval", "contract", 1000, 25000);
    static IDisposable Frame(ReplayTimeProvider time) => time.EnterReplayFrame(time.Identity.RunId, time.WorkerGenerationId, Guid.NewGuid());
    static void Due(ReplayTimeProvider time)
    {
        time.AdvanceClockTo(At.AddSeconds(1));
        using (Frame(time)) time.DispatchDueTimers();
    }

    [Fact]
    public void Exact_deadline_terminalizes_once_and_snapshot_never_releases_unobserved_working_order()
    {
        var f = Setup(); var store = new InMemoryEmulatorLedgerStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var request = Order(f.Clock); ledger.Place(request);
        f.Time.AdvanceClockTo(At.AddSeconds(1));
        Assert.Equal(74999, ledger.Snapshot().AvailableFunds);
        Assert.False(Assert.Single(store.Load()!.Orders).Cancelled);
        using (Frame(f.Time)) f.Time.DispatchDueTimers();
        var terminal = Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Cancelled);
        Assert.Equal("EM.ORDER.EXPIRED", terminal.Category); Assert.True(terminal.ExecutionFinal);
        Assert.Equal(request.OperationId, terminal.OperationId); Assert.Equal(request.ComponentId, terminal.ComponentId);
        Assert.Equal(f.Clock.UtcNow, terminal.OccurredAtUtc); Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(100000, ledger.Snapshot().CashBalance); Assert.Equal(100000, ledger.Snapshot().AvailableFunds);
        ledger.CommitBacktestingAccountRefresh(f.Clock); ledger.Place(request);
        Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Cancelled);
        Assert.DoesNotContain(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Execution);
    }

    [Fact]
    public void Expiry_uses_current_due_frame_and_waits_for_actual_terminal_and_account_publication()
    {
        var f = Setup(); var barrier = new ReplayCausalBarrier(f.Time.Identity);
        var work = new ReplayCausalWorkRegistry(f.Time, barrier, 100); work.RequireFrames();
        using var context = new BacktestingBrokerObservationContext(f.Time, work, "BACKTEST");
        var store = new InMemoryEmulatorLedgerStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store, context);
        var first = barrier.BeginFrame(f.Time.Identity, 1);
        using (work.EnterRoot(first)) ledger.Place(Order(f.Clock));
        var ack = Assert.Single(store.Load()!.Observations);
        context.ConfirmOrderPublished(ack.ObservationId);
        var initial = ledger.Snapshot(); context.ConfirmAccountSnapshotPublished(initial.Generation, initial.SourceSequence);
        first.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, barrier.OutstandingCount);
        f.Time.AdvanceClockTo(At.AddSeconds(1)); var due = barrier.BeginFrame(f.Time.Identity, 2);
        using (work.EnterRoot(due)) f.Time.DispatchDueTimers();
        due.CompleteAfterDurableEffectsRegistered(); Assert.True(barrier.OutstandingCount > 0);
        var expired = Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Cancelled);
        using (context.EnterOrder(expired.ObservationId)) Assert.Equal(due.FrameId, f.Time.ReplayFrameId);
        context.ConfirmOrderPublished(expired.ObservationId); Assert.True(barrier.OutstandingCount > 0);
        var head = ledger.Snapshot();
        using (context.EnterAccountSnapshot(head.Generation, head.SourceSequence)) Assert.Equal(due.FrameId, f.Time.ReplayFrameId);
        context.ConfirmAccountSnapshotPublished(head.Generation, head.SourceSequence); Assert.Equal(0, barrier.OutstandingCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Previously_cancelled_or_filled_order_does_not_create_an_expiry_fact(bool filled)
    {
        var f = Setup(); var store = new InMemoryEmulatorLedgerStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var request = Order(f.Clock); ledger.Place(request);
        if (filled) ledger.PublishBacktestingQuote(f.Clock, new("ES20261218", 7400, 7400.25m, 10, 10, f.Clock.UtcNow, 1, 1,
            f.Clock.IsolationScope + "/Databento/GLBX.MDP3/controlled-expiry"));
        else ledger.Cancel(new("BACKTEST", request.BrokerOrderId, Guid.NewGuid(), 1));
        var before = store.Load()!.CommitRevision; Due(f.Time);
        Assert.Equal(before, store.Load()!.CommitRevision);
        Assert.DoesNotContain(store.Load()!.Observations, x => x.Category == "EM.ORDER.EXPIRED");
    }

    [Fact]
    public void Partially_filled_order_expires_only_remaining_quantity_and_preserves_position_and_fee()
    {
        var f = Setup(); var store = new InMemoryEmulatorLedgerStore();
        // Version-one intraday ES cash deliberately permits only one contract.
        // Exercise general emulator partial quantity using its existing principal policy.
        var ledger = new EmulatorLedger(f.Scenario with { MaximumStrategyUnitsPerFill = 1,
            StartingCash = 1000000, FuturesCashPolicy = EmulatorFuturesCashPolicies.LegacyPrincipal,
            IntradayFuturesMarginPerContractUsd = null }, f.Clock, store);
        ledger.Place(Order(f.Clock, 2));
        ledger.PublishBacktestingQuote(f.Clock, new("ES20261218", 7400, 7400.25m, 2, 2, f.Clock.UtcNow, 1, 1,
            f.Clock.IsolationScope + "/Databento/GLBX.MDP3/controlled-expiry"));
        Assert.Equal(1, Assert.Single(ledger.Snapshot().Positions).SignedQuantity);
        Due(f.Time);
        var head = ledger.Snapshot(); Assert.Equal(1, Assert.Single(head.Positions).SignedQuantity);
        Assert.Equal(629986.50m, head.CashBalance); Assert.Equal(head.CashBalance, head.AvailableFunds);
        Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Execution);
        Assert.True(Assert.Single(store.Load()!.Orders).Cancelled);
        Assert.False(Assert.Single(store.Load()!.Orders).Filled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Restored_order_is_scheduled_or_swept_only_on_explicit_committed_account_refresh(bool alreadyDue)
    {
        var f = Setup(); var store = new InMemoryEmulatorLedgerStore();
        new EmulatorLedger(f.Scenario, f.Clock, store).Place(Order(f.Clock));
        var resumedTime = new ReplayTimeProvider(alreadyDue ? At.AddSeconds(1) : At, f.Time.Identity);
        var resumedClock = new BacktestingEmulatorClock(resumedTime);
        var restored = new EmulatorLedger(f.Scenario, resumedClock, store);
        Assert.Null(resumedTime.NextTimerUtc); Assert.Equal(74999, restored.Snapshot().AvailableFunds);
        using (Frame(resumedTime)) restored.CommitBacktestingAccountRefresh(resumedClock);
        if (!alreadyDue) Due(resumedTime);
        Assert.True(Assert.Single(store.Load()!.Orders).Cancelled);
        Assert.Equal(100000, restored.Snapshot().AvailableFunds);
    }

    [Fact]
    public void Uncertain_placement_never_schedules_unconfirmed_order_and_recovery_schedules_the_exact_committed_order()
    {
        var f = Setup(); var store = new FailingStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var request = Order(f.Clock); store.FailAfterSave = true;
        Assert.Throws<IOException>(() => ledger.Place(request));
        Assert.Null(f.Time.NextTimerUtc);
        store.FailAfterSave = false;
        using (Frame(f.Time)) ledger.CommitBacktestingAccountRefresh(f.Clock);
        Assert.Equal(At.AddSeconds(1), f.Time.NextTimerUtc); Due(f.Time);
        Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Cancelled);
        Assert.Single(store.Load()!.Orders);
    }

    [Fact]
    public void Uncertain_expiry_commit_preserves_identical_terminal_fact_and_recovers_without_duplicate()
    {
        var f = Setup(); var store = new FailingStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        ledger.Place(Order(f.Clock)); store.FailAfterSave = true;
        Assert.Throws<IOException>(() => Due(f.Time));
        var original = Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Cancelled);
        store.FailAfterSave = false;
        using (Frame(f.Time)) ledger.CommitBacktestingAccountRefresh(f.Clock);
        Assert.Equal(original, Assert.Single(store.Load()!.Observations, x => x.Kind == FrameworkObservationKind.Cancelled));
        Assert.Equal(100000, ledger.Snapshot().AvailableFunds);
    }

    [Fact]
    public void Delayed_acceptance_schedules_expiry_only_after_the_outer_confirmed_broker_response_commit()
    {
        var f = Setup(); var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(f.Scenario with { ReplayBrokerResponseLatency = TimeSpan.FromMilliseconds(250) }, f.Clock, store);
        using (Frame(f.Time)) ledger.Place(Order(f.Clock));
        Assert.Empty(store.Load()!.Orders); Assert.Equal(At.AddMilliseconds(250), f.Time.NextTimerUtc);
        f.Time.AdvanceClockTo(At.AddMilliseconds(250));
        using (Frame(f.Time)) f.Time.DispatchDueTimers();
        Assert.Single(store.Load()!.Orders); Assert.Equal(At.AddSeconds(1), f.Time.NextTimerUtc);
        Due(f.Time);
        Assert.Single(store.Load()!.Observations, x => x.Category == "EM.ORDER.EXPIRED" && x.ExecutionFinal);
        Assert.Null(store.Load()!.PendingReplayOperations);
    }

    sealed class FailingStore : IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner = new();
        public bool FailAfterSave { get; set; }
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint checkpoint)
        {
            inner.Save(checkpoint);
            if (FailAfterSave) throw new IOException("Injected uncertain durable commit.");
        }
    }
}
