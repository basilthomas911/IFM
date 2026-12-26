using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>The local replay runtime uses the same console decorator as remote Development market data.</summary>
public static class ReplayMarketOutlookConsoleComposition
{
    public static void Apply(IServiceCollection services)
    {
        if(services.Any(value=>value.ServiceType==typeof(MarketOutlookConsolePublisher)))return;
        services.AddSingleton<MarketOutlookConsolePublisher>(provider=>new(
            provider.GetRequiredService<LatestMarketOutlookSnapshotPublisher>(),
            provider.GetRequiredService<IStatusConsoleEventProducer>(),provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<MarketOutlookConsolePublisher>>(),provider.GetService<IReplayClockBinding>()));
        services.RemoveAll<IMarketOutlookSnapshotPublisher>();
        services.AddSingleton<IMarketOutlookSnapshotPublisher>(provider=>provider.GetRequiredService<MarketOutlookConsolePublisher>());
        services.AddHostedService(provider=>provider.GetRequiredService<MarketOutlookConsolePublisher>());
    }
}
