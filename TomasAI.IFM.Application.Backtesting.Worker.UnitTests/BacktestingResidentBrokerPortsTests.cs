using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Resident routing/normal-engine mechanics, not PostgreSQL lifecycle qualification.
public sealed class BacktestingResidentBrokerPortsTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    sealed record Run(ResidentReplayRunContext Context, ReplayTimeProvider Time,
        BacktestingEmulatorClock Clock, EmulatorLedger Ledger, InMemoryEmulatorLedgerStore Store);

    static Run Register(ResidentReplayRunRouter router, ITradeBroker? suppliedBroker = null)
    {
        var time = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1));
        var clock = new BacktestingEmulatorClock(time);
        var barrier = new ReplayCausalBarrier(time.Identity);
        var work = new ReplayCausalWorkRegistry(time, barrier);
        var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(clock.CreateScenario("BACKTEST", 1_000_000, 1, TimeSpan.FromSeconds(2)), clock, store);
        var orders = new TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution.EmulatedOrderExecutionBroker(ledger);
        var account = new TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount.EmulatedBrokerAccount(ledger);
        var broker = suppliedBroker ?? new InteractiveBrokersEmulatorTradeBroker(orders, account, timeProvider: time);
        var state = new BacktestingResidentEmulatorState(clock, ledger, broker);
        return new(router.Register(time, barrier, work, state), time, clock, ledger, store);
    }

    static FrameworkOrderRequest Order(Run run, string id, bool close = false) => new("BACKTEST", id,
        Guid.NewGuid(), Guid.NewGuid(), FrameworkOrderShape.FuturesOutright, close,
        [new(Guid.NewGuid(), "ES", close ? -1 : 1, null, null, null, 50)],
        close ? -7401 : 7402, close ? -7401 : 7402, close ? -7401 : 7402, .25m,
        run.Clock.UtcNow.AddHours(1), "controlled approval", "controlled reference", 1000, 1000);

    static FrameworkMarketQuote Quote(Run run, long sequence = 1) => new("ES", 7400, 7400.25m, 1, 1,
        run.Clock.UtcNow, 1, sequence, run.Clock.IsolationScope + "/Databento/GLBX.MDP3/1/10252/controlled-unit-fixture");

    [Fact]
    public async Task SameResidentPortsExecuteTwoFreshLedgersAndKeepTheirActualCommittedResults()
    {
        var router = new ResidentReplayRunRouter();
        var orders = new BacktestingResidentFrameworkOrderExecutionBroker(router);
        var account = new BacktestingResidentFrameworkBrokerAccount(router);
        var application = new BacktestingResidentTradeBroker(router);
        var first = Register(router);
        var second = Register(router);
        foreach (var run in new[] { first, second })
        {
            using var scope = router.EnterRun(run.Context);
            Assert.Equal(1_000_000m, (await account.GetSnapshotAsync()).CashBalance);
            Assert.Empty((await application.GetAccountSnapshotAsync()).Positions);
            Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, (await orders.PlaceAsync(Order(run, "open"))).Outcome);
            Assert.Equal(1, await orders.PublishMarketQuoteAsync(Quote(run)));
            run.Time.AdvanceClockTo(Start.AddSeconds(1));
            Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, (await orders.PlaceAsync(Order(run, "close", true))).Outcome);
            Assert.Equal(1, await orders.PublishMarketQuoteAsync(Quote(run, 2) with { Bid = 7401.25m, Ask = 7401.5m }));
            Assert.Empty((await application.GetAccountSnapshotAsync()).Positions);
            Assert.Equal(1_000_048m, (await account.GetSnapshotAsync()).CashBalance);
            Assert.NotNull(run.Store.Load());
            Assert.NotEmpty(run.Ledger.Journal);
            var restored = new EmulatorLedger(run.Clock.CreateScenario("BACKTEST", 1_000_000, 1, TimeSpan.FromSeconds(2)), run.Clock, run.Store);
            Assert.Empty(restored.Snapshot().Positions);
            Assert.Equal(1_000_048m, restored.Snapshot().CashBalance);
        }
        Assert.NotEqual(first.Context.RunId, second.Context.RunId);
        Assert.NotSame(first.Ledger, second.Ledger);
        Assert.Equal(first.Ledger.Snapshot().CashBalance, second.Ledger.Snapshot().CashBalance);
    }

    [Fact]
    public async Task ExplicitCapturedCallbackUpdatesItsOriginalRunWhileSuccessorScopeIsActive()
    {
        var router = new ResidentReplayRunRouter();
        var orders = new BacktestingResidentFrameworkOrderExecutionBroker(router);
        var first = Register(router);
        var second = Register(router);
        ResidentReplayRunRouter.CapturedRun original;
        using (router.EnterRun(first.Context)) original = router.CaptureCurrent();
        using (router.EnterRun(second.Context))
        {
            using (original.Enter())
            {
                await orders.PlaceAsync(Order(first, "original-late-order"));
                await orders.PublishMarketQuoteAsync(Quote(first));
            }
            Assert.Single(first.Ledger.Snapshot().Positions);
            Assert.Empty(second.Ledger.Snapshot().Positions);
            Assert.Equal(1_000_000m, second.Ledger.Snapshot().CashBalance);
            Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        }
        original.Dispose();
    }

    [Fact]
    public async Task ObservationStreamKeepsInvocationRunWhenEnumeratedUnderAnotherRun()
    {
        var router = new ResidentReplayRunRouter();
        var orders = new BacktestingResidentFrameworkOrderExecutionBroker(router);
        var first = Register(router);
        var second = Register(router);
        IAsyncEnumerable<FrameworkBrokerObservation> original;
        using (router.EnterRun(first.Context))
        {
            await orders.PlaceAsync(Order(first, "first-only"));
            original = orders.ObserveAsync();
        }
        using (router.EnterRun(second.Context))
        {
            await orders.PlaceAsync(Order(second, "second-only"));
            await using var reader = original.GetAsyncEnumerator();
            Assert.True(await reader.MoveNextAsync());
            Assert.Equal("first-only", reader.Current.BrokerOrderId);
            Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        }
    }

    [Fact]
    public async Task AsyncApplicationOperationRetainsOriginalRunUntilItsActualCompletion()
    {
        var pending = new TaskCompletionSource<BrokerAccountSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var underlying = Substitute.For<ITradeBroker>();
        underlying.AccountAlias.Returns("BACKTEST");
        underlying.GetAccountSnapshotAsync(Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<BrokerAccountSnapshot>(pending.Task));
        var router = new ResidentReplayRunRouter();
        var first = Register(router, underlying);
        var second = Register(router);
        var resident = new BacktestingResidentTradeBroker(router);
        ValueTask<BrokerAccountSnapshot> actual;
        using (router.EnterRun(first.Context)) actual = resident.GetAccountSnapshotAsync();
        Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        using (router.EnterRun(second.Context))
        {
            pending.SetResult(new("BACKTEST", "USD", 123m, 123m, true, true, 1, Start.UtcDateTime, []));
            Assert.Equal(123m, (await actual).CashBalance);
            Assert.Equal(1_000_000m, (await resident.GetAccountSnapshotAsync()).CashBalance);
        }
        router.Release(first.Context);
    }

    [Fact]
    public async Task AsyncQuoteApplicationRetainsItsOriginalRunWithoutRedirectingToSuccessor()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var underlying = Substitute.For<ITradeBroker>();
        underlying.AccountAlias.Returns("BACKTEST");
        underlying.PublishMarketQuoteAsync(Arg.Any<BrokerMarketQuote>(), Arg.Any<CancellationToken>())
            .Returns(_ => new ValueTask<int>(pending.Task));
        var router = new ResidentReplayRunRouter();
        var first = Register(router, underlying);
        var second = Register(router);
        var resident = new BacktestingResidentTradeBroker(router);
        ValueTask<int> actual;
        using (router.EnterRun(first.Context))
            actual = resident.PublishMarketQuoteAsync(new("ES", 7400, 7400.25m, 1, 1, Start.UtcDateTime, 1, 1));
        Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        using (router.EnterRun(second.Context))
        {
            pending.SetResult(1);
            Assert.Equal(1, await actual);
            Assert.Empty(second.Ledger.Snapshot().Positions);
            Assert.Equal(1_000_000m, second.Ledger.Snapshot().CashBalance);
        }
        router.Release(first.Context);
    }

    [Fact]
    public void NoImplicitCurrentRunFallbackAndReleasedContextCannotReattach()
    {
        var router = new ResidentReplayRunRouter();
        var account = new BacktestingResidentFrameworkBrokerAccount(router);
        var run = Register(router);
        Assert.Throws<InvalidOperationException>(() => account.GetSnapshotAsync());
        IAsyncEnumerable<FrameworkBrokerObservation> original;
        using (router.EnterRun(run.Context)) original = account.ObserveAsync();
        router.Release(run.Context);
        Assert.Throws<InvalidOperationException>(() => router.EnterRun(run.Context));
        Assert.Throws<InvalidOperationException>(() => account.GetSnapshotAsync());
        Assert.Equal(0, router.RetainedContextCount);
        Assert.Throws<InvalidOperationException>(() => original.GetAsyncEnumerator());
    }

    [Fact]
    public void CompositeStateCannotPointToAnotherRunsLedger()
    {
        var router = new ResidentReplayRunRouter();
        var first = Register(router);
        var time = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(time.Identity);
        var wrong = router.Register(time, barrier, new(time, barrier), first.Context.State);
        using var scope = router.EnterRun(wrong);
        Assert.Throws<InvalidDataException>(() => new BacktestingResidentFrameworkBrokerAccount(router).GetSnapshotAsync());
    }

    [Fact]
    public void ExistingEngineClockAndAccountOwnershipChecksRemainRequired()
    {
        var router = new ResidentReplayRunRouter();
        var first = Register(router);
        var second = Register(router);
        Assert.Throws<InvalidOperationException>(() => new BacktestingResidentEmulatorState(first.Clock, second.Ledger));
        var mismatched = Substitute.For<ITradeBroker>();
        mismatched.AccountAlias.Returns("OTHER");
        Assert.Throws<InvalidDataException>(() => new BacktestingResidentEmulatorState(first.Clock, first.Ledger, mismatched));
    }
}
