using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Shared.Identity;
using TomasAI.IFM.Framework.MarketData.DataBento;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayNormalReferencePersistenceTests
{
    [Fact]
    public void ReferenceAuthorityUsesNormalApplicationPortRatherThanStateOnlyContext()
    {
        var state=Substitute.For<IMarketDataServiceStateStore>();
        var normal=new DatabentoMarketDataServiceStore(state,Substitute.For<IWatchdogObservationPersistence>(),Substitute.For<ISequenceIdDbContext>());
        var services=new ServiceCollection();
        services.AddSingleton(state);services.AddSingleton<IMarketDataServiceStore>(normal);
        using var provider=services.BuildServiceProvider();
        var resolved=ReplayNormalReferencePersistence.Resolve(provider,new DatabentoMarketDataRuntimeOptions{
            FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),Contracts=[]});
        Assert.Same(normal,resolved.Store);Assert.NotSame(state,resolved.Store);
    }
}
