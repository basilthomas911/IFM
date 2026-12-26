using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Pricing;
namespace Ifm.SnapshotFinancialNormalRoot;
public static class FinancialRootPreparationServices
{
 public static void Install(IServiceCollection services){services.TryAddSingleton<EsDailySnapshotPreparationMemory>();services.TryAddSingleton<EsDailySnapshotPreparationOwner>();services.TryAddSingleton<EsDailySnapshotFinancialMemory>();services.TryAddSingleton<EsDailySnapshotFinancialOwner>();services.TryAddSingleton(new PricingSourceClockPolicy(0));}
}
