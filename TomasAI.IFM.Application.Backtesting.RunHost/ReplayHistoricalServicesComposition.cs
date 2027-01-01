using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayHistoricalServicesComposition
{
    public static void Apply(IServiceCollection services, ReplayHistoricalPackage package, ReplayTimeProvider clock, HarnessRunScope owner)
    {
        if (!Path.IsPathFullyQualified(package.PackageRoot) || package.Inputs is not {Length:>0 and <=128} || package.Profiles is not {Length:>0 and <=128})
            throw new InvalidDataException("REPLAY.HISTORY.PACKAGE_REQUIRED");
        // The package data owns series mappings. Ordinary acquisition owns validation and durable completion.
        var options = new DatabentoHistoricalOptions { SeriesProfiles=package.Profiles.Select(profile=>profile with {Symbols=(string[])profile.Symbols.Clone()}).ToArray(),
            StagingRoot=Path.GetDirectoryName(owner.ResolveMutableFile("historical-staging/anchor"))! };
        // Authenticate and detach package inputs before delayed service resolution or clock advancement.
        var source=new ReplayHistoricalProvider(package.PackageRoot,package.Inputs,clock,owner);
        services.AddSingleton(options);
        services.AddSingleton(source);
        services.RemoveAll<IMarketDataHistoricalProvider>();services.AddSingleton<IMarketDataHistoricalProvider>(source);
        services.RemoveAll<IHistoricalProviderAvailability>();services.AddSingleton<IHistoricalProviderAvailability>(source);
        services.RemoveAll<IMarketDataHistoricalApi>();
        services.AddSingleton<IMarketDataHistoricalApi>(provider=>new DatabentoHistoricalApi(provider.GetRequiredService<ReplayHistoricalProvider>(),
            new ConfiguredHistoricalSeriesRequestResolver(options,provider.GetRequiredService<IMarketSessionCalendar>()),
            provider.GetRequiredService<IMarketSessionCalendar>(),options,clock));
        services.RemoveAll<HistoricalDataLoader>();
        services.AddSingleton(provider=>new HistoricalDataLoader(provider.GetRequiredService<IMarketDataHistoricalApi>(),
            provider.GetRequiredService<IHistoricalDataLoaderStore>(),provider.GetRequiredService<IHistoricalObservationStore>(),
            provider.GetRequiredService<IHistoricalReplayPublisher>(),provider.GetRequiredService<IMarketSessionCalendar>(),clock));
    }
}
