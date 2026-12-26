using Ifm.SnapshotPresentationStreamNormalRoot;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
namespace SnapshotPresentationStreamNormalRoot.UnitTests;
public class ActualStreamConsumerCompositionTests
{
 [Fact]public async Task PublicNormalRootResolvesActualConsumerInBothContainersWithoutNetworkOrActorStart()
 {
  var path=Path.GetFullPath(Path.Combine(".artifacts","sp17","consumer-di",Guid.NewGuid().ToString("N")));Directory.CreateDirectory(path);
  var config=new ConfigurationManager();config[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;config["AppSettings:Fmp:Enabled"]="false";config["Backtesting:MutableDirectory"]=path;config["Actors:RealtimeMailboxes:Directory"]=Path.Combine(path,"mailboxes");
  foreach(var p in BacktestingRunStoragePaths.Create(path))config[p.Key]=p.Value;
  var services=new ServiceCollection();using var c=new Container();services.AddSimpleInjector(c,o=>o.DisposeContainerWithServiceProvider=false);services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton<TimeProvider>(TimeProvider.System);services.AddSingleton<IHostEnvironment>(new Env{ContentRootPath=path});services.AddLogging();services.AddSingleton<ILogger>(NullLogger.Instance);
  CoreServiceRegistration.RegisterServices(services,config,NullLogger.Instance,new Env{ContentRootPath=path},TimeProvider.System);PresentationStreamQueryRestrictions.Close(services,c);
  await using var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});provider.UseSimpleInjector(c);
  var first=provider.GetRequiredService<IActorConsumer>();var second=provider.GetRequiredService<IContainerInstance>().Resolve<IActorConsumer>();
  Assert.Equal("TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsActorConsumer",first.GetType().FullName);Assert.Equal(first.GetType(),second.GetType());
  Assert.Empty(provider.GetServices<IHostedService>());
 }
 sealed class Env:IHostEnvironment{public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="PresentationConsumerDI";public string ContentRootPath{get;set;}="";public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
}
