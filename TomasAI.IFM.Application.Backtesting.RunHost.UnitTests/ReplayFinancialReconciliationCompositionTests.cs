using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Real service provider, ActivatorUtilities, owning factory and all
/// three concrete contexts. No database or financial operation is invoked.</summary>
public sealed class ReplayFinancialReconciliationCompositionTests
{
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(new(2026, 11, 3, 23, 5, 2, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        internal readonly InMemoryEmulatorLedgerStore Store = new();
        internal readonly EmulatorLedger Ledger;
        internal readonly IFinancialQueryStore Financial = Substitute.For<IFinancialQueryStore>();
        internal readonly ServiceProvider Services;
        readonly EventSourceActorDbContext events;
        internal Fixture(string? missing = null)
        {
            var settings = new DbConnectionSettings();
            foreach (var key in new[] { TradeDbContext.TradeDbConnection, PortfolioDbContext.PortfolioDbConnection,
                EventSourceActorDbContext.EventSourceActorDbConnection })
                settings.Add(key, "Host=127.0.0.1;Port=1;Database=ifm_backtest_composition;Pooling=false", "System.Data.Postgres");
            TradeDbContext? trades = null; PortfolioDbContext? portfolio = null; EventSourceActorDbContext? source = null;
            var factory = new DbContextFactory(new DbContextResolver(type =>
            {
                var owner = type.GenericTypeArguments.Single();
                if (owner == typeof(TradeDbContext)) return missing == "TradeDb" ? null! : trades!;
                if (owner == typeof(PortfolioDbContext)) return missing == "PortfolioDb" ? null! : portfolio!;
                if (owner == typeof(EventSourceActorDbContext)) return missing == "ActorEventSourceDb" ? null! : source!;
                throw new InvalidOperationException("Unrelated context requested during completion preparation.");
            }));
            trades = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance, Clock);
            portfolio = new(settings, NullLogger<DbProvider>.Instance);
            events = source = new(settings, factory, NullLogger<DbProvider>.Instance, timeProvider: Clock);
            var services = new ServiceCollection(); services.AddSingleton<IDbContextFactory>(factory);
            if (missing != "Financial") services.AddSingleton(Financial);
            // Intentionally no ITradeDbReadContext/IPortfolioDbReadContext alias:
            // this is the actual failed Core registration shape.
            Services = services.BuildServiceProvider();
            var brokerClock = new BacktestingEmulatorClock(Clock);
            Ledger = new(brokerClock.CreateScenario("COMPOSITION-ONLY", 50_000, 1, TimeSpan.FromSeconds(2)), brokerClock, Store);
        }
        public async ValueTask DisposeAsync() { await Services.DisposeAsync(); await ((IAsyncDisposable)events).DisposeAsync(); }
    }

    [Fact]
    public async Task RealCompletionActivatorBindsAllThreeOwningContextsWithoutReadAliasesOrEarlyReconciliation()
    {
        await using var fixture = new Fixture(); var before = fixture.Ledger.LedgerHash;
        Assert.Null(fixture.Services.GetService<ITradeDbReadContext>());
        Assert.Null(fixture.Services.GetService<IPortfolioDbReadContext>());
        var result = ReplayFinancialReconciliationComposition.Create(fixture.Services, fixture.Ledger, fixture.Store, fixture.Clock);
        Assert.NotNull(result); Assert.Empty(fixture.Financial.ReceivedCalls());
        Assert.Equal(before, fixture.Ledger.LedgerHash); Assert.Null(fixture.Store.Load());
    }

    [Theory]
    [InlineData("TradeDb")]
    [InlineData("PortfolioDb")]
    [InlineData("ActorEventSourceDb")]
    [InlineData("Financial")]
    public async Task MissingRequiredCompletionOwnerRejectsPreparationWithoutExecutingFinancialOrBrokerWork(string owner)
    {
        await using var fixture = new Fixture(owner); var before = fixture.Ledger.LedgerHash;
        var error = Assert.Throws<InvalidOperationException>(() => ReplayFinancialReconciliationComposition.Create(
            fixture.Services, fixture.Ledger, fixture.Store, fixture.Clock));
        if (owner != "Financial") Assert.Equal("BACKTEST.RECONCILIATION.OWNING_CONTEXT_MISSING:" + owner, error.Message);
        Assert.Empty(fixture.Financial.ReceivedCalls()); Assert.Equal(before, fixture.Ledger.LedgerHash);
        Assert.Null(fixture.Store.Load());
    }
}
