using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public static class ReplayNormalReferencePersistence
{
    public static ReplayEsReferencePersistence Resolve(IServiceProvider services,DatabentoMarketDataRuntimeOptions options)
        =>new(services.GetRequiredService<IMarketDataServiceStore>(),new DatabentoContractRegistrationRegistry([],options));
}
