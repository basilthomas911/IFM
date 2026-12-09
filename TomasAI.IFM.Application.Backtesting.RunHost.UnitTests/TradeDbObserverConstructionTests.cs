using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class TradeDbObserverConstructionTests
{
    [Fact]
    public void Normal_SimpleInjector_repository_and_owning_factory_resolve_without_observer_configuration()
    {
        using var container = new Container();
        var settings = new DbConnectionSettings().Add(TradeDbContext.TradeDbConnection,
            "Host=127.0.0.1;Port=1;Database=ifm_backtest_constructor_only;Pooling=false", "System.Data.Postgres");
        var factory = new DbContextFactory(new DbContextResolver(container.GetInstance));
        container.RegisterInstance<IDbConnectionSettings>(settings);
        container.RegisterInstance<IDbContextFactory>(factory);
        container.RegisterInstance(Substitute.For<ISequenceIdGenerator>());
        container.RegisterInstance<ILogger<DbProvider>>(NullLogger<DbProvider>.Instance);
        container.RegisterInstance<TimeProvider>(TimeProvider.System);
        container.Register<IObjectRepository<TradeDbContext>, TradeDbContext>(Lifestyle.Singleton);
        container.Verify();
        var repository = container.GetInstance<IObjectRepository<TradeDbContext>>();
        Assert.IsType<TradeDbContext>(repository);
        Assert.Same(repository, factory.TradeDb);
        Assert.DoesNotContain(container.GetCurrentRegistrations(), registration => registration.ServiceType == typeof(PostgresQueryTimeout));
        var constructor = Assert.Single(typeof(TradeDbContext).GetConstructors());
        Assert.Equal(new[] { typeof(IDbConnectionSettings), typeof(IDbContextFactory), typeof(ISequenceIdGenerator),
            typeof(ILogger<DbProvider>), typeof(TimeProvider) }, constructor.GetParameters().Select(parameter => parameter.ParameterType));
    }
}
