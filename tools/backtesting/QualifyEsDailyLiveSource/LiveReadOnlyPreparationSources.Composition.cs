using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
namespace IFM.Qualification.EsDailyLiveSource;
public static partial class LiveReadOnlyPreparationSources
{
 public static IServiceCollection Create(IDbConnectionSettings actual,IConfiguration config,TimeProvider clock,IMarketSessionCalendar calendar)
 {
  var timeout=config.GetValue("IN04:QueryTimeoutSeconds",30);if(timeout is<1 or>120)throw new InvalidDataException("IN04.LIVE.READONLY_QUERY_BOUND_INVALID");
  var settings=ReadOnlySettings(actual,timeout);var logger=NullLogger<DbProvider>.Instance;var deny=new DeniedSequenceAllocation();
  var repositories=new Dictionary<Type,Lazy<object>>();var factory=new DbContextFactory(new DbContextResolver(type=>repositories.TryGetValue(type,out var value)?value.Value:throw new NotSupportedException("IN04.LIVE.DATABASE_CAPABILITY_NOT_ADMITTED")));
  void Add<T>(Func<T> create)where T:IObjectRepository=>repositories.Add(typeof(IObjectRepository<T>),new(()=>create()!));
  Add(()=>new ConfigurationDbContext(settings,factory,logger,clock));Add(()=>new SecuritiesDbContext(settings,factory,logger));Add(()=>new EventSourceActorDbContext(settings,factory,logger,timeProvider:clock));
  Add(()=>new ReferenceDbContext(settings,factory,deny,logger));Add(()=>new MarketDataDbContext(settings,factory,deny,logger,clock,calendar));
  var services=new ServiceCollection();services.AddSingleton<IConfiguration>(config);services.AddSingleton(clock);services.AddSingleton(calendar);
  services.AddSingleton<IDbConnectionSettings>(settings);services.AddSingleton<IDbContextFactory>(factory);services.AddSingleton<ISequenceIdGenerator>(deny);
  services.AddSingleton<IConfigurationDbContext>(_=>factory.ConfigurationDb);services.AddSingleton<IEventSourceActorDbContext>(_=>factory.ActorEventSourceDb);
  services.AddSingleton<ISecuritiesDbContext>(_=>factory.SecuritiesDb);services.AddSingleton<IMarketDataDbContext>(_=>factory.MarketDataDb);services.AddSingleton<IReferenceDbContext>(_=>factory.ReferenceDb);
  services.AddSingleton<IMarketDataQueryApi>(_=>MarketDataQueries(factory));services.AddSingleton<IParameterSetsApi>(_=>ParameterQueries(factory.ConfigurationDb));services.AddSingleton<IDownloadLogQueryApi>(_=>new ReadOnlyDownloadQueries(factory));
  services.AddSingleton(EsDailyConfiguredAccountScope.FromConfiguration(config));services.AddSingleton(new EsDailyCanonicalLimits(config.GetValue("AppSettings:EsDailySnapshot:MaximumDepth",128),config.GetValue("AppSettings:EsDailySnapshot:MaximumBytes",4*1024*1024),config.GetValue("AppSettings:EsDailySnapshot:MaximumCollectionCount",100000)));services.AddSingleton(new PricingSourceClockPolicy(config.GetValue("IN04:MaximumSourceClockLeadMilliseconds",0)));
  var capabilities=new StrategyCatalogCapabilityRegistry(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.TradeSelectionCatalogCapabilities.Create()
   .Concat(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.CompositionCatalogCapabilities.Create())
   .Concat(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model.RiskCatalogCapabilities.Create()));
  services.AddSingleton<IStrategyCatalogCapabilities>(capabilities);services.AddSingleton<IStrategyCatalogReferences>(new StrategyCatalogReferenceAdapter(factory));services.AddSingleton<IStrategyDeploymentReader>(new StrategyCatalogQualification(capabilities,new StrategyCatalogReferenceAdapter(factory)));
  services.AddSingleton(new EsDailySourceReadStore(factory.ActorEventSourceDb));var facts=new MarketConditionCalendarFactsCache();services.AddSingleton(facts);services.AddSingleton(new MarketConditionEventRiskAdapter(factory,new ReadOnlyDownloadQueries(factory),timeProvider:clock,sourceFacts:facts));
  return services;
 }
}
