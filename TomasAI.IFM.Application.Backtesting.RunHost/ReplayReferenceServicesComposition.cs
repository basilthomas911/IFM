using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Shared.MarketData.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayReferenceServicesComposition
{
    public static ReplayReferenceServiceBinding Apply(IServiceCollection services,ReplayReferenceDataPackage package,ReplayTimeProvider clock)
    {
        var source=new ReplayReferenceData(package,clock);
        _=package.TreasuryPublications.RequiredValueDate(clock.GetUtcNow());
        services.RemoveAll<IEconomicCalendar>();services.AddSingleton<IEconomicCalendar>(source);
        services.RemoveAll<ITreasuryCurve>();services.AddSingleton<ITreasuryCurve>(source);
        services.RemoveAll<ITreasuryCurveIdentity>();services.AddSingleton<ITreasuryCurveIdentity>(source);
        services.RemoveAll<TreasuryRateConversionPolicy>();services.AddSingleton(package.TreasuryConvention);
        services.RemoveAll<TreasuryPublicationPolicy>();services.AddSingleton(package.TreasuryPublications);
        // A single normal pricing owner preserves freshness, convention and retry policy for both API and workflow consumers.
        services.RemoveAll<TreasuryPricingProvider>();
        var pricing=new TreasuryPricingProvider(source,clock);services.AddSingleton(_=>pricing);
        return new(source,token=>pricing.GetAsync(clock.GetUtcNow(),0,package.TreasuryPublications,package.TreasuryConvention,token));
    }
}
