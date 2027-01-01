using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
public static class EsDailySnapshotPresentationRegistration
{
 public static IServiceCollection AddEsDailySnapshotPresentation(this IServiceCollection services,IConfiguration configuration,string environment)
 {
  services.TryAddSingleton(new EsDailyPresentationScope(configuration["AppSettings:EsDailySnapshot:Namespace"]??"IFM."+environment,
   configuration["AppSettings:EsDailySnapshot:EvaluationScopeId"]??"ES.Daily.StrategyWorkflow.v1",
   configuration.GetValue<int?>("AppSettings:EsDailySnapshot:Presentation:TimeoutMilliseconds")??2000));
  services.TryAddSingleton<IEsDailyPresentationReader>(provider=>new EsDailyPresentationReader(provider.GetRequiredService<IPostgresEventTransaction>(),provider.GetRequiredService<EsDailyPresentationScope>()));
  return services;
 }
}
