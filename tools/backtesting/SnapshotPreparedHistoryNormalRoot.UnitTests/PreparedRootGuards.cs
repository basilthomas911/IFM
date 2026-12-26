using Ifm.SnapshotPreparedHistoryNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Distributed;
using SimpleInjector;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed class PreparedRootGuards
{
 [Theory][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)]
 public void Actual_financial_and_cache_factories_are_denied_before_construction(int choice)
 {
  var type=new[]{typeof(ITradeBroker),typeof(IPortfolioFinancialApi),typeof(IDistributedCache),typeof(EsDailyNativeIntake)}[choice];
  var calls=0;var services=new ServiceCollection();services.AddSingleton(type,_=>{calls++;throw new Exception("POISON_MUST_NOT_RUN");});
  using var injector=new Container();injector.Register(type,()=>{calls++;throw new Exception("POISON_MUST_NOT_RUN");},Lifestyle.Singleton);
  PreparedRootRestrictions.Close(services,injector);using var provider=services.BuildServiceProvider();
  if(typeof(Microsoft.Extensions.Hosting.IHostedService).IsAssignableFrom(type))Assert.Null(provider.GetService(type));else{var ms=Assert.Throws<InvalidOperationException>(()=>provider.GetRequiredService(type));Assert.Contains("PREPARED.ROOT.FINANCIAL_OR_HOST_RESOLUTION_DENIED",ms.ToString());}
  var si=Assert.Throws<ActivationException>(()=>injector.GetInstance(type));Assert.Contains("PREPARED.ROOT.FINANCIAL_OR_HOST_RESOLUTION_DENIED",si.ToString());Assert.Equal(0,calls);
 }
 [Fact]public void Actual_metadata_registry_is_closed_and_cannot_be_mutated_via_returned_arrays()
 {
  var registry=new PreparedHistoryActorRegistry();var expected=registry.ImplementationTypes;Assert.Equal(11,expected.Length);Assert.Contains(expected,t=>t.Name=="FuturesContractQueryActor");Assert.Contains(expected,t=>t.Name=="EsDailyStrategyQueryActor");Assert.Contains(expected,t=>t.Name=="EsDailyStrategyHistoryCommandActor");Assert.Contains(expected,t=>t.Name=="StrategyCatalogCommandActor");Assert.Contains(expected,t=>t.Name=="ParameterPreparationQueryActor");Assert.DoesNotContain(expected,t=>t.Name.Contains("Financial")||t.Name.Contains("Broker")||t.Name.Contains("TradeExecution"));
  var escaped=registry.ImplementationTypes;escaped[0]=typeof(string);Assert.Equal(expected,registry.ImplementationTypes);registry.RequireExact(registry);
 }
}
