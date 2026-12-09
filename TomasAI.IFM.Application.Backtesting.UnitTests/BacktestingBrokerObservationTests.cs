using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class BacktestingBrokerObservationTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static (ReplayTimeProvider Clock, ReplayCausalBarrier Barrier, ReplayCausalWorkRegistry Work,
        BacktestingBrokerObservationContext Context, ReplayCausalBarrier.Work Root) Create(int maximumMessages = 100)
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = new ReplayTimeProvider(At, generation);
        var barrier = new ReplayCausalBarrier(generation); var work = new ReplayCausalWorkRegistry(clock, barrier, maximumMessages);
        work.RequireFrames(); return (clock, barrier, work, new(clock, work, "BACKTEST"), barrier.BeginFrame(generation, 1));
    }
    static FrameworkBrokerObservation Fact(long sequence, FrameworkObservationKind kind) => new()
    {
        Kind = kind, ObservationId = Guid.NewGuid(), AccountAlias = "BACKTEST", BrokerOrderId = "controlled-order",
        SourceEpoch = 1, SourceSequence = sequence, OccurredAtUtc = At.UtcDateTime
    };

    [Fact]
    public void Order_and_coalesced_account_work_release_only_their_covered_source_head()
    {
        var f = Create(); var order = Fact(1, FrameworkObservationKind.Acknowledged); var account = Fact(2, FrameworkObservationKind.AccountSnapshot);
        using (f.Work.EnterRoot(f.Root))
        {
            f.Context.Prepare([order], 1, 1)!.ConfirmCommitted();
            f.Context.Prepare([account], 1, 2)!.ConfirmCommitted();
        }
        f.Root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(3, f.Barrier.OutstandingCount);
        using (f.Context.EnterOrder(order.ObservationId)) Assert.Equal(f.Root.FrameId, f.Clock.ReplayFrameId);
        Assert.Null(f.Clock.ReplayFrameId); f.Context.ConfirmOrderPublished(order.ObservationId);
        Assert.Equal(2, f.Barrier.OutstandingCount);
        using (f.Context.EnterAccountSnapshot(1, 1)) Assert.Equal(f.Root.FrameId, f.Clock.ReplayFrameId);
        f.Context.ConfirmAccountSnapshotPublished(1, 1); Assert.Equal(1, f.Barrier.OutstandingCount);
        using (f.Context.EnterAccountSnapshot(1, 2)) Assert.Equal(f.Root.FrameId, f.Clock.ReplayFrameId);
        f.Context.ConfirmAccountSnapshotPublished(1, 2); Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    [Fact]
    public void Account_coverage_uses_the_committed_account_head_instead_of_market_execution_sequence()
    {
        var f = Create(); var fact = Fact(41071461, FrameworkObservationKind.Execution) with { SourceEpoch = 77 };
        using (f.Work.EnterRoot(f.Root)) f.Context.Prepare([fact], 1, 3)!.ConfirmCommitted();
        f.Root.CompleteAfterDurableEffectsRegistered();
        using (f.Context.EnterOrder(fact.ObservationId)) { }
        f.Context.ConfirmOrderPublished(fact.ObservationId);
        using (f.Context.EnterAccountSnapshot(1, 3)) Assert.Equal(f.Root.FrameId, f.Clock.ReplayFrameId);
        f.Context.ConfirmAccountSnapshotPublished(1, 3); Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    [Fact]
    public void Callback_retries_restore_the_same_message_origin_and_do_not_relabel_explicit_reconciliation()
    {
        var f = Create(); var fact = Fact(1, FrameworkObservationKind.Acknowledged);
        using (f.Work.EnterRoot(f.Root)) f.Context.Prepare([fact], 1, 1)!.ConfirmCommitted();
        var first = new object(); var retry = new object();
        using (f.Context.EnterOrder(fact.ObservationId)) f.Context.RestoreOrderPublicationOrigin(fact.ObservationId, first);
        using (f.Context.EnterOrder(fact.ObservationId)) f.Context.RestoreOrderPublicationOrigin(fact.ObservationId, retry);
        Assert.Equal(MessageOrigins.Get(first), MessageOrigins.Get(retry)); Assert.NotNull(MessageOrigins.Get(first)?.ReplayMessageId);
        var reconciliation = new object();
        using (f.Work.EnterRoot(f.Root)) f.Context.RestoreOrderPublicationOrigin(fact.ObservationId, reconciliation);
        Assert.Null(MessageOrigins.Get(reconciliation));
        var snapshotId = Guid.NewGuid(); first = new(); retry = new();
        using (f.Context.EnterAccountSnapshot(1, 1)) f.Context.RestoreAccountPublicationOrigin(snapshotId, first);
        using (f.Context.EnterAccountSnapshot(1, 1)) f.Context.RestoreAccountPublicationOrigin(snapshotId, retry);
        Assert.Equal(MessageOrigins.Get(first), MessageOrigins.Get(retry));
        f.Context.ConfirmOrderPublished(fact.ObservationId); f.Context.ConfirmAccountSnapshotPublished(1, 1);
        f.Root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    [Fact]
    public void Logical_account_refresh_registers_work_before_a_timer_root_completes()
    {
        var f = Create();
        using var timer = f.Context.CreateAccountRefreshTimer(() => (1, 27), TimeSpan.FromSeconds(1));
        Assert.False(f.Context.HasPendingAccountSnapshots); f.Root.CompleteAfterDurableEffectsRegistered();
        f.Clock.AdvanceClockTo(At.AddSeconds(1));
        Assert.False(f.Context.HasPendingAccountSnapshots);
        var root = f.Barrier.BeginFrame(f.Clock.Identity, 2);
        using (f.Work.EnterRoot(root)) f.Clock.DispatchDueTimers();
        root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(1, f.Barrier.OutstandingCount);
        using (f.Context.EnterAccountSnapshot(1, 27)) Assert.Equal(root.FrameId, f.Clock.ReplayFrameId);
        f.Context.ConfirmAccountSnapshotPublished(1, 27); Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    sealed class AmbiguousStore(bool afterWrite) : IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner = new();
        internal bool Fail = true;
        internal int Saves;
        internal EmulatorLedgerCheckpoint? Attempted;
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint checkpoint)
        {
            Saves++; Attempted ??= checkpoint;
            if (Fail)
            {
                Fail = false; if (afterWrite) inner.Save(checkpoint);
                throw new IOException("Controlled financial commit uncertainty.");
            }
            inner.Save(checkpoint);
        }
    }
    static FrameworkOrderRequest Order(BacktestingEmulatorClock clock) => new("BACKTEST", "controlled-order",
        Guid.NewGuid(), Guid.NewGuid(), FrameworkOrderShape.FuturesOutright, false,
        [new(Guid.NewGuid(), "ES20261218", 1, null, null, null, 50)], 7400, 7400, 7400, .25m,
        clock.UtcNow.AddHours(1), "controlled broker callback approval", "controlled broker callback reference", 1000, 1000);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ambiguous_financial_commit_retains_original_callback_work_and_recovers_exact_facts(bool afterWrite)
    {
        var f = Create(); var clock = new BacktestingEmulatorClock(f.Clock); var store = new AmbiguousStore(afterWrite);
        var ledger = new EmulatorLedger(clock.CreateScenario("BACKTEST", 1_000_000, 1, TimeSpan.FromSeconds(2)), clock, store, f.Context);
        var request = Order(clock);
        using (f.Work.EnterRoot(f.Root))
        {
            Assert.Throws<IOException>(() => ledger.Place(request));
            Assert.False(ledger.Snapshot().Complete); Assert.False(ledger.Snapshot().NewRiskAllowed);
            Assert.Equal(3, f.Barrier.OutstandingCount); // root + order callback + account head
            var original = store.Attempted!.Observations.ToArray();
            Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(request).Outcome);
            Assert.Equal(original, store.Load()!.Observations);
            Assert.Equal(3, f.Barrier.OutstandingCount);
        }
        f.Root.CompleteAfterDurableEffectsRegistered();
        var fact = Assert.Single(store.Load()!.Observations);
        using (f.Context.EnterOrder(fact.ObservationId)) ledger.AcknowledgeOrderObservation(fact.ObservationId);
        f.Context.ConfirmOrderPublished(fact.ObservationId);
        Assert.Equal(1, f.Barrier.OutstandingCount);
        using (f.Context.EnterAccountSnapshot(fact.SourceEpoch, fact.SourceSequence)) Assert.Equal(f.Root.FrameId, f.Clock.ReplayFrameId);
        f.Context.ConfirmAccountSnapshotPublished(fact.SourceEpoch, fact.SourceSequence);
        Assert.Equal(0, f.Barrier.OutstandingCount); Assert.Single(ledger.Journal);
        Assert.Equal(1_000_000m, ledger.Snapshot().CashBalance); Assert.Empty(ledger.Snapshot().Positions);
    }

    [Fact]
    public void Capacity_rejection_rolls_back_partial_preparation_before_financial_storage_is_attempted()
    {
        var f = Create(maximumMessages: 1); var clock = new BacktestingEmulatorClock(f.Clock); var store = new AmbiguousStore(false) { Fail = false };
        var ledger = new EmulatorLedger(clock.CreateScenario("BACKTEST", 1_000_000, 1, TimeSpan.FromSeconds(2)), clock, store, f.Context);
        using (f.Work.EnterRoot(f.Root)) Assert.Throws<InvalidOperationException>(() => ledger.Place(Order(clock)));
        Assert.Equal(0, store.Saves); Assert.Empty(ledger.Journal); Assert.Equal(1, f.Barrier.OutstandingCount);
        f.Root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, f.Barrier.OutstandingCount);
    }

    [Fact]
    public void Another_clock_or_account_cannot_bind_the_callback_owner_even_with_identical_run_identifiers()
    {
        var f = Create(); var foreign = new BacktestingEmulatorClock(new(At, f.Clock.Identity));
        Assert.Throws<InvalidOperationException>(() => new EmulatorLedger(foreign.CreateScenario("BACKTEST", 1_000_000, 1,
            TimeSpan.FromSeconds(2)), foreign, new InMemoryEmulatorLedgerStore(), f.Context));
        var clock = new BacktestingEmulatorClock(f.Clock);
        Assert.Throws<InvalidOperationException>(() => new EmulatorLedger(clock.CreateScenario("OTHER", 1_000_000, 1,
            TimeSpan.FromSeconds(2)), clock, new InMemoryEmulatorLedgerStore(), f.Context));
    }
}
