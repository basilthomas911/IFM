using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed record PreparedResolvedService(string Service,string ActualImplementation,string ActualAssembly);
public sealed partial class PreparedHistoryRootFacade
{
 PreparedResolvedService[] resolvedServices=[];
 public PreparedResolvedService[] ReadActualServiceResolution()=>(PreparedResolvedService[])resolvedServices.Clone();
 void ResolveActualFacadeServicesBeforeImport()
 {
  var required=PreparedFacadeServiceGraph.RequiredTypes();
  var resolved=new List<PreparedResolvedService>();foreach(var type in required){try{var value=provider.GetRequiredService(type);var actual=value.GetType();resolved.Add(new(type.FullName!,actual.FullName!,actual.Assembly.FullName!));resolvedServices=resolved.ToArray();}catch(Exception error){throw new InvalidOperationException("PREPARED.ROOT.SERVICE_PREFLIGHT_FAILED:"+type.FullName,error);}}
  if(provider.GetRequiredService<EsDailySnapshotPreparationOwner>().ExecuteTask is not null)throw new InvalidOperationException("PREPARED.ROOT.MANUAL_OWNER_MUST_NOT_START_POLLING");
 }
}



public static class PreparedFacadeServiceGraph
{
 static readonly Type[] required=[typeof(IActorService),typeof(IActorSupervisor),typeof(IContainerInstance),typeof(IEventSourceActorDbContext),typeof(IDbContextFactory),typeof(IMarketSessionCalendar),typeof(TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore),typeof(IParameterSetsApi),typeof(IParameterAccessPolicy),typeof(IEsDailyArchiveImportReader),typeof(IEsDailyDeploymentActivationGate),typeof(IEsDailyDeploymentEffects),typeof(EsDailySnapshotPreparationOwner),typeof(EsDailySnapshotPreparationMemory),typeof(EsDailyConfiguredAccountScope),typeof(EsDailyCanonicalLimits),typeof(EsDailySourceReadStore),typeof(IConfigurationDbContext),typeof(IStrategyDeploymentReader),typeof(TomasAI.IFM.Domain.MarketData.Shared.ServiceApi.IMarketDataQueryApi),typeof(TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy),typeof(IJSActorConsumer),typeof(TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsJetStreamConsumerOptions)];
 public static Type[] RequiredTypes()=>(Type[])required.Clone();
}
