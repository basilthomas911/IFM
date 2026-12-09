using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

// Controlled execution mechanics only. Quotes/orders here are labelled test
// inputs, not a historical strategy signal or a production actor round trip.
public sealed class BacktestingEmulatorClockTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static (ReplayTimeProvider Time, BacktestingEmulatorClock Clock, EmulatorScenario Scenario) Fixture()
    {
        var time = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1));
        var clock = new BacktestingEmulatorClock(time);
        return (time, clock, clock.CreateScenario("BACKTEST", 1_000_000, 1, TimeSpan.FromSeconds(2)));
    }
    static FrameworkOrderRequest Order(IEmulatorClock clock, string id, bool close = false) => new("BACKTEST", id,
        Guid.NewGuid(), Guid.NewGuid(), FrameworkOrderShape.FuturesOutright, close,
        [new(Guid.NewGuid(), "ES", close ? -1 : 1, null, null, null, 50)],
        close ? -7401 : 7402, close ? -7401 : 7402, close ? -7401 : 7402, .25m,
        clock.UtcNow.AddHours(1), "controlled approval", "controlled reference", 1000, 1000);
    static EmulatorQuote Quote(BacktestingEmulatorClock clock, long sequence = 1) => new("ES", 7400, 7400.25m, 1, 1,
        clock.UtcNow, 1, sequence, clock.IsolationScope + "/Databento/GLBX.MDP3/1/10252/controlled-unit-fixture");

    [Fact]
    public void ControlledRunClockAndScopedPublishedQuotesCanCloseAnEnginePosition()
    {
        var f = Fixture(); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order(f.Clock, "open")).Outcome);
        Assert.Equal(1, ledger.PublishQuote(Quote(f.Clock)));
        Assert.Single(ledger.Snapshot().Positions);
        f.Time.AdvanceClockTo(Start.AddSeconds(1));
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(Order(f.Clock, "close", true)).Outcome);
        Assert.Equal(1, ledger.PublishQuote(Quote(f.Clock, 2) with { Bid = 7401.25m, Ask = 7401.5m }));
        Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(1_000_048m, ledger.Snapshot().CashBalance); // 1 ES point * 50 - two $1 fees.
        Assert.Equal(ledger.Snapshot().CashBalance, ledger.Snapshot().AvailableFunds);
        Assert.All(ledger.Journal, value => Assert.InRange(value.AtUtc, Start.UtcDateTime, f.Clock.UtcNow));
    }

    [Fact]
    public void HistoricalClockCannotEnterDevelopmentOrDisablePublishedQuoteProtection()
    {
        var f = Fixture();
        Assert.Throws<ArgumentException>(() => new EmulatorLedger(f.Scenario with { IsolationScope = "development-trading" }, f.Clock));
        Assert.Throws<ArgumentException>(() => new EmulatorLedger(f.Scenario with { RequirePublishedMarketQuotes = false }, f.Clock));
        Assert.Throws<ArgumentException>(() => new EmulatorLedger(f.Scenario with { Faults = new() }, f.Clock));
        Assert.Throws<ArgumentException>(() => new EmulatorLedger(f.Scenario, new SystemEmulatorClock()));
    }

    [Theory]
    [InlineData(-3)]
    [InlineData(3)]
    public void OriginalFreshnessRulesApplyToLogicalUtcInsteadOfTodaysDate(int seconds)
    {
        var f = Fixture(); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        ledger.Place(Order(f.Clock, "open"));
        Assert.Equal(0, ledger.PublishQuote(Quote(f.Clock) with { MarketTimeUtc = f.Clock.UtcNow.AddSeconds(seconds) }));
        Assert.Empty(ledger.Snapshot().Positions);
    }

    [Fact]
    public void LiveOrAnotherRunsQuoteCannotFillTheHistoricalLedger()
    {
        var f = Fixture(); var other = Fixture(); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        ledger.Place(Order(f.Clock, "open"));
        Assert.Equal(0, ledger.PublishQuote(Quote(f.Clock) with { MarketDataSource = "Databento/GLBX.MDP3/1/10252" }));
        Assert.Equal(0, ledger.PublishQuote(Quote(other.Clock)));
        Assert.False(ledger.TryMatch("open", [Quote(f.Clock)]));
        Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(1, ledger.PublishQuote(Quote(f.Clock)));
    }

    [Fact]
    public void ANewRunCannotLoadAnOldRunCheckpointEvenWithTheSameAccount()
    {
        var first = Fixture(); var second = Fixture(); var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(first.Scenario, first.Clock, store);
        ledger.Place(Order(first.Clock, "open"));
        Assert.Throws<InvalidDataException>(() => new EmulatorLedger(second.Scenario, second.Clock, store));
        Assert.Throws<InvalidDataException>(() => new EmulatorLedger(first.Scenario with { IsolationScope = "isolated-test", RequirePublishedMarketQuotes = false }, new SystemEmulatorClock(), store));
        Assert.NotEmpty(ledger.Journal);
    }

    [Fact]
    public void Withdrawn_book_survives_reload_blocks_old_liquidity_and_preserves_financial_history()
    {
        var f = Fixture(); var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var original = Quote(f.Clock);
        Assert.Equal(0, ledger.PublishQuote(original));
        ledger.Place(Order(f.Clock, "open"));
        Assert.True(ledger.HasFreshMarketQuotes("open"));
        Assert.False(ledger.WithdrawQuote("ES", f.Clock.UtcNow, 1, 2, "backtesting/foreign/Databento/GLBX.MDP3"));
        Assert.True(ledger.HasFreshMarketQuotes("open"));
        var journal = ledger.Journal.ToArray(); var cash = ledger.Snapshot().CashBalance;
        Assert.True(ledger.WithdrawQuote("ES", f.Clock.UtcNow, 1, 2, original.MarketDataSource));
        Assert.False(ledger.HasFreshMarketQuotes("open"));
        Assert.False(ledger.SimulateOfflineFill("open", 1));
        Assert.Equal(0, ledger.PublishQuote(original));
        Assert.False(ledger.WithdrawQuote("ES", f.Clock.UtcNow, 1, 2, original.MarketDataSource));
        Assert.Equal(journal, ledger.Journal); Assert.Equal(cash, ledger.Snapshot().CashBalance);
        var restored = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.False(restored.HasFreshMarketQuotes("open")); Assert.False(restored.SimulateOfflineFill("open", 1));
        Assert.Empty(restored.Snapshot().Positions);
        Assert.Equal(1, restored.PublishQuote(Quote(f.Clock, 3)));
        Assert.Single(restored.Snapshot().Positions);
    }

    sealed class CountingStore : IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner = new();
        internal int Writes;
        internal EmulatorLedgerCheckpoint? Checkpoint => inner.Load();
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint checkpoint) { inner.Save(checkpoint); Writes++; }
    }

    [Fact]
    public void TenThousandIdleReplayQuotesDoNotCreateFinancialRevisionsOrUnmatchedReceipts()
    {
        var f = Fixture(); var store = new CountingStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var writes = store.Writes; var journal = ledger.Journal.ToArray();
        for (var sequence = 1; sequence <= 10_000; sequence++)
            Assert.Equal(0, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, sequence)));
        Assert.Equal(writes, store.Writes); Assert.Equal(journal, ledger.Journal);
        Assert.Empty(store.Checkpoint?.QuoteReceipts ?? []);
        ledger.Place(Order(f.Clock, "open"));
        Assert.True(ledger.HasFreshMarketQuotes("open"));
        Assert.False(ledger.SimulateOfflineFill("open", 1));
        Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(1, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, 10_001)));
        Assert.Single(ledger.Snapshot().Positions);
        Assert.Single(store.Checkpoint!.QuoteReceipts!);
    }

    [Fact]
    public void ReplayWorkingButUnexecutableOrdersDoNotPersistEachUnmatchedQuoteAndNextRealBookCanFill()
    {
        var f = Fixture(); var store = new CountingStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        ledger.Place(Order(f.Clock, "open")); var writes = store.Writes;
        for (var sequence = 1; sequence <= 1000; sequence++)
            Assert.Equal(0, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, sequence) with { Bid = 7410, Ask = 7410.25m }));
        Assert.Equal(writes, store.Writes); Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(1, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, 1001)));
        Assert.Equal(writes + 1, store.Writes);
        Assert.Equal(0, ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock, 1001)));
        Assert.Equal(writes + 1, store.Writes);
        var restored = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.Single(restored.Snapshot().Positions);
        Assert.Equal(ledger.Snapshot().CashBalance, restored.Snapshot().CashBalance);
        Assert.Equal(ledger.Journal.ToArray(), restored.Journal.ToArray());
    }

    [Fact]
    public void ReplayWithdrawalPersistsOnceAndRecoveryNeverRevivesItsPreviouslyExecutableBook()
    {
        var f = Fixture(); var store = new CountingStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var quote = Quote(f.Clock);
        ledger.PublishBacktestingQuote(f.Clock, quote); ledger.Place(Order(f.Clock, "open"));
        var writes = store.Writes;
        for (var sequence = 2; sequence <= 1000; sequence++)
            Assert.True(ledger.WithdrawBacktestingQuote(f.Clock, "ES", f.Clock.UtcNow, 1, sequence, quote.MarketDataSource));
        Assert.Equal(writes + 1, store.Writes); Assert.False(ledger.HasFreshMarketQuotes("open"));
        var restored = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.False(restored.HasFreshMarketQuotes("open"));
        Assert.False(restored.SimulateOfflineFill("open", 1));
        Assert.Equal(0, restored.PublishBacktestingQuote(f.Clock, quote));
        Assert.Empty(restored.Snapshot().Positions);
    }

    [Fact]
    public void ReplayQuoteFastPathRequiresExactClockAndRejectsChangedLatestSourceIdentity()
    {
        var f = Fixture(); var other = Fixture(); var ledger = new EmulatorLedger(f.Scenario, f.Clock);
        Assert.Throws<InvalidOperationException>(() => ledger.PublishBacktestingQuote(other.Clock, Quote(f.Clock)));
        Assert.Throws<InvalidOperationException>(() => ledger.WithdrawBacktestingQuote(other.Clock, "ES", f.Clock.UtcNow, 1, 1, Quote(f.Clock).MarketDataSource));
        ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock));
        Assert.Throws<InvalidDataException>(() => ledger.PublishBacktestingQuote(f.Clock, Quote(f.Clock) with { Bid = 7399.75m }));
        Assert.Empty(ledger.Snapshot().Positions); Assert.Empty(ledger.Journal);
    }

    [Fact]
    public void ExplicitLogicalAccountRefreshCommitsARealRevisionWithoutChangingFinancialHistory()
    {
        var f = Fixture(); var store = new CountingStore(); var ledger = new EmulatorLedger(f.Scenario, f.Clock, store);
        var initial = ledger.Snapshot(); var writes = store.Writes; var journal = ledger.Journal.ToArray();
        f.Time.AdvanceClockTo(Start.AddSeconds(1));
        var head = ledger.CommitBacktestingAccountRefresh(f.Clock);
        var refreshed = ledger.Snapshot();
        Assert.Equal(initial.SourceSequence + 1, head.SourceSequence);
        Assert.Equal(head.SourceSequence, refreshed.SourceSequence); Assert.Equal(writes + 1, store.Writes);
        Assert.Equal(f.Clock.UtcNow, refreshed.AsOfUtc); Assert.Equal(initial.CashBalance, refreshed.CashBalance);
        Assert.Equal(initial.AvailableFunds, refreshed.AvailableFunds); Assert.Equal(journal, ledger.Journal);
        Assert.Empty(refreshed.Positions);
        var restored = new EmulatorLedger(f.Scenario, f.Clock, store);
        Assert.Equal(head.SourceSequence, restored.Snapshot().SourceSequence);
        Assert.Throws<InvalidOperationException>(() => ledger.CommitBacktestingAccountRefresh(Fixture().Clock));
    }
}
