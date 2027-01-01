using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public static class PreparedManualOwningServices
{
 public static void Install(IServiceCollection services){services.TryAddSingleton<EsDailySnapshotPreparationMemory>();services.TryAddSingleton<EsDailySnapshotPreparationOwner>();services.TryAddSingleton(new TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy(0));}
 internal static bool IsManualOwner(Type type)=>type==typeof(EsDailySnapshotPreparationOwner);
}
