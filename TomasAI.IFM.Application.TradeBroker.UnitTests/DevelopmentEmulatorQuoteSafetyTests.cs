using Xunit;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class DevelopmentEmulatorQuoteSafetyTests
{
    static EmulatorScenario Scenario => EmulatorScenario.Development("EMU") with {
        IsolationScope = "development-trading", RequirePublishedMarketQuotes = true };
    static EmulatorQuote Quote(DateTime at, long sequence = 1) => new("ES", 7400, 7400.25m, 1, 1, at, 1, sequence, "Databento/GLBX.MDP3/1/10252");
    static FrameworkOrderRequest Order(string id) => new("EMU", id, Guid.NewGuid(), Guid.NewGuid(),
        FrameworkOrderShape.FuturesOutright, false,
        [new(Guid.NewGuid(), "ES", 1, null, null, null, 50)], 7500, 7500, 7500, .25m,
        DateTime.UtcNow.AddMinutes(5), "approval", "reference", 1000, 1000);

    [Fact]
    public void Direct_synthetic_quotes_cannot_fill_development_orders()
    {
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock());
        ledger.Place(Order("order"));
        Assert.False(ledger.TryMatch("order", [Quote(DateTime.UtcNow)]));
        Assert.Equal(0, ledger.PublishQuote(Quote(DateTime.UtcNow) with { MarketDataSource = null }));
        Assert.False(ledger.SimulateOfflineFill("order", 1));
        Assert.DoesNotContain(ledger.Journal, x => x.Kind == "Execution");
    }

    [Fact]
    public void Original_fresh_book_fills_once_and_shared_liquidity_cannot_be_reused()
    {
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock());
        ledger.Place(Order("first")); ledger.Place(Order("second"));
        var quote = Quote(DateTime.UtcNow);
        Assert.Equal(1, ledger.PublishQuote(quote));
        Assert.Equal(0, ledger.PublishQuote(quote));
        Assert.False(ledger.SimulateOfflineFill("second", 1));
        Assert.Equal(1, ledger.PublishQuote(Quote(DateTime.UtcNow, 2)));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(5)]
    public void Stale_and_future_books_are_not_cached_or_executed(int seconds)
    {
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock());
        ledger.Place(Order("order"));
        Assert.Equal(0, ledger.PublishQuote(Quote(DateTime.UtcNow.AddSeconds(seconds))));
        Assert.False(ledger.SimulateOfflineFill("order", 1));
    }

    [Fact]
    public void Test_scope_cannot_load_development_checkpoint_even_with_same_account()
    {
        var store = new InMemoryEmulatorLedgerStore();
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock(), store);
        ledger.Place(Order("order"));
        Assert.Throws<InvalidDataException>(() => new EmulatorLedger(EmulatorScenario.Development("EMU"), new SystemEmulatorClock(), store));
        Assert.Throws<InvalidDataException>(() => new EmulatorLedger(Scenario with { AccountAlias = "OTHER" }, new SystemEmulatorClock(), store));
        Assert.NotNull(new EmulatorLedger(Scenario, new SystemEmulatorClock(), store));
    }

    [Fact]
    public void Late_books_and_forged_prices_or_depth_cannot_replace_the_original_book()
    {
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock());
        var quote = Quote(DateTime.UtcNow, 2);
        Assert.Equal(0, ledger.PublishQuote(quote));
        Assert.Equal(0, ledger.PublishQuote(quote with { SourceSequence = 1, Bid = 10, Ask = 11 }));
        ledger.Place(Order("order"));
        Assert.False(ledger.TryMatch("order", [quote with { Bid = 10, Ask = 11 }]));
        Assert.False(ledger.TryMatch("order", [quote with { BidSize = 100, AskSize = 100 }]));
        Assert.True(ledger.TryMatch("order", [quote]));
    }

    [Fact]
    public async Task Application_adapter_preserves_provider_provenance_to_the_development_matcher()
    {
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock());
        var broker = new InteractiveBrokersEmulatorTradeBroker(
            new TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution.EmulatedOrderExecutionBroker(ledger),
            new TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount.EmulatedBrokerAccount(ledger));
        ledger.Place(Order("order"));
        var quote = Quote(DateTime.UtcNow);
        Assert.Equal(1, await broker.PublishMarketQuoteAsync(new(quote.ContractId, quote.Bid, quote.Ask,
            quote.BidSize, quote.AskSize, quote.MarketTimeUtc, quote.SourceEpoch, quote.SourceSequence, quote.MarketDataSource)));
    }

    [Fact]
    public void Sell_limit_7800_cannot_fill_against_a_real_7410_book_even_through_offline_simulation()
    {
        var ledger = new EmulatorLedger(Scenario, new SystemEmulatorClock());
        var opening = Order("opening") with { Legs = [new(Guid.NewGuid(), "ES", 2, null, null, null, 50)] };
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(opening).Outcome);
        Assert.Equal(1, ledger.PublishQuote(Quote(DateTime.UtcNow) with { Bid = 7353, Ask = 7353, BidSize = 2, AskSize = 2 }));
        var closing = Order("closing") with { IsClosing = true,
            Legs = [new(Guid.NewGuid(), "ES", -2, null, null, null, 50)],
            SignedNetDebitLimit = -7800, MinimumLimit = -7800, MaximumLimit = -7800 };
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(closing).Outcome);
        var cash = ledger.Snapshot().CashBalance;
        var market = Quote(DateTime.UtcNow, 2) with { Bid = 7410, Ask = 7410.25m, BidSize = 2, AskSize = 2 };
        Assert.Equal(0, ledger.PublishQuote(market));
        Assert.False(ledger.SimulateOfflineFill("closing", 1));
        Assert.False(ledger.TryMatch("closing", [market with { Bid = 7800, Ask = 7800 }]));
        Assert.Equal(cash, ledger.Snapshot().CashBalance);
        Assert.Equal(2, ledger.RemainingStrategyUnits("closing"));
        Assert.DoesNotContain(ledger.Reconcile("closing"), x => x.Kind == FrameworkObservationKind.Execution);
    }

    [Fact]
    public void Production_fault_injection_is_rejected()
        => Assert.Throws<ArgumentException>(() => new EmulatorLedger(Scenario with { Faults = new() }, new SystemEmulatorClock()));
}
