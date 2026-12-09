using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplaySubscriptionReconciliationCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActualCachedBusinessPersistenceIsRequiredWhileFactoryContextsMayBeTransient(bool substitutePersistence)
    {
        var settings = new DbConnectionSettings().Add(MarketDataServiceDbContext.MarketDataServiceDbConnection,
            "Host=127.0.0.1;Port=1;Database=ifm_backtest_composition", "System.Data.Postgres");
        MarketDataServiceDbContext NewContext() => new(settings, NullLogger<DbProvider>.Instance);
        var cached = NewContext();
        var services = new ServiceCollection().AddSingleton(cached)
            .AddSingleton<IDurableSubscriptionIntentStore>(p => new DurableSubscriptionIntentStore(substitutePersistence ? NewContext() : p.GetRequiredService<MarketDataServiceDbContext>()))
            .AddSingleton<IDbContextFactory>(new DbContextFactory(new DbContextResolver(_ => NewContext())));
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory>();
        Assert.NotSame(factory.MarketDataServiceDb, factory.MarketDataServiceDb);
        if (substitutePersistence)
            Assert.Throws<InvalidOperationException>(() => ReplaySubscriptionReconciliationComposition.RequireBusinessPersistence(provider, provider.GetRequiredService<IDurableSubscriptionIntentStore>()));
        else
            ReplaySubscriptionReconciliationComposition.RequireBusinessPersistence(provider, provider.GetRequiredService<IDurableSubscriptionIntentStore>());
        // Port1 means any accidental query would fail; construction is read-free.
    }
}
