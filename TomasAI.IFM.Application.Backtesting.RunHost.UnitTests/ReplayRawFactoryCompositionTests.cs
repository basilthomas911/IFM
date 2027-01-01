using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayRawFactoryCompositionTests
{
    [Fact]
    public void Both_containers_use_same_normal_factory_decorator_and_supported_raw_access_never_resolves_Cql()
    {
        var resolver=Substitute.For<IDbContextResolver>();var market=Substitute.For<IMarketDataDbContext>();
        resolver.Resolve<MarketDataDbContext>().Returns(market);
        resolver.Resolve<TradeTickQuoteDbContext>().Returns(_=>throw new InvalidOperationException("Original Cql is not selected."));
        var services=new ServiceCollection();services.AddSingleton(resolver);services.AddSingleton<IDbContextFactory,DbContextFactory>();
        using var container=new Container();container.Options.AllowOverridingRegistrations=true;
        container.RegisterSingleton<IDbContextFactory>(()=>throw new InvalidOperationException("Original crosswire must not be resolved during composition."));
        IServiceProvider? bridge=null;
        ReplayRawFactoryComposition.Apply(services,container,()=>bridge,()=>throw new InvalidOperationException("Authentic source owner is not prepared."));
        using var provider=services.BuildServiceProvider();bridge=provider;
        var actual=provider.GetRequiredService<IDbContextFactory>();Assert.Same(actual,container.GetInstance<IDbContextFactory>());
        Assert.Same(market,actual.MarketDataDb);
        Assert.True(actual.TradeTickQuoteDb.SupportsRawFuturesTradeStreaming);Assert.Same(actual.TradeTickQuoteDb,actual.TradeTickQuoteDb.DbReader);
        resolver.DidNotReceive().Resolve<TradeTickQuoteDbContext>();
        Assert.Throws<InvalidOperationException>(()=>{_ = actual.TradeTickQuoteDb.GetRawFuturesTradeWindowAsync("ES20261218",new(2026,11,4),new(14,25),new(14,26),default);});
        resolver.DidNotReceive().Resolve<TradeTickQuoteDbContext>();
        Assert.Throws<InvalidOperationException>(()=>{_ = actual.TradeTickQuoteDb.DbWriter;});
    }
}
