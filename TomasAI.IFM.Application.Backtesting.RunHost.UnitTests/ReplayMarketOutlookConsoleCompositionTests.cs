using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayMarketOutlookConsoleCompositionTests
{
    [Fact]
    public void Local_replay_publishes_through_the_same_hosted_console_instance_and_registration_is_idempotent()
    {
        var services=new ServiceCollection();services.AddLogging();services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton(Substitute.For<IStatusConsoleEventProducer>());
        services.AddSingleton(new LatestMarketOutlookSnapshotPublisher(Substitute.For<IDbContextFactory>(),Substitute.For<IActorSupervisor>(),
            new MarketOutlookSnapshotPersistencePolicy(MarketOutlookSnapshotSource.Synthetic),NullLogger<LatestMarketOutlookSnapshotPublisher>.Instance));
        services.AddSingleton<IMarketOutlookSnapshotPublisher>(provider=>provider.GetRequiredService<LatestMarketOutlookSnapshotPublisher>());
        ReplayMarketOutlookConsoleComposition.Apply(services);ReplayMarketOutlookConsoleComposition.Apply(services);
        using var provider=services.BuildServiceProvider();
        var publisher=provider.GetRequiredService<MarketOutlookConsolePublisher>();
        Assert.Same(publisher,provider.GetRequiredService<IMarketOutlookSnapshotPublisher>());
        Assert.Same(publisher,Assert.Single(provider.GetServices<IHostedService>()));
        Assert.Empty(publisher.ReadRecentNotices());
    }
}
