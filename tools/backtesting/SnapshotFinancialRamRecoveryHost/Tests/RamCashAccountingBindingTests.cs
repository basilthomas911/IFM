using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

public sealed class RamCashAccountingBindingTests
{
 [Theory]
 [InlineData(FuturesCashAccountingPolicy.IntradayEsVariationMargin)]
 [InlineData(FuturesCashAccountingPolicy.LegacyPrincipal)]
 public void ExplicitRunPolicyReplacesDefaultsInBothOwnerContainers(string selected)
 {
  var services=new ServiceCollection();services.AddSingleton(new FuturesCashAccountingPolicy(FuturesCashAccountingPolicy.LegacyPrincipal));
  using var container=new Container();container.Options.AllowOverridingRegistrations=true;
  container.RegisterInstance(new FuturesCashAccountingPolicy(FuturesCashAccountingPolicy.LegacyPrincipal));
  var settings=new BacktestingNormalFinancialSettings("isolated",100000,1,TimeSpan.FromSeconds(1),selected,50000,0,null);
  BacktestingNormalFinancialInfrastructure.ConfigureCashAccounting(services,container,settings);
  using var provider=services.BuildServiceProvider();
  Assert.Equal(selected,provider.GetRequiredService<FuturesCashAccountingPolicy>().Version);
  Assert.Same(provider.GetRequiredService<FuturesCashAccountingPolicy>(),container.GetInstance<FuturesCashAccountingPolicy>());
  Assert.Single(services,descriptor=>descriptor.ServiceType==typeof(FuturesCashAccountingPolicy));
 }
 [Theory][InlineData("2.19",true)][InlineData("0.65",false)]
 public void StoneXFinancialCompositionRequiresTheSameExplicitEconomics(string feeText,bool valid)
 {
  var services=new ServiceCollection();using var container=new Container();
  var fee=decimal.Parse(feeText,System.Globalization.CultureInfo.InvariantCulture);
  var settings=new BacktestingNormalFinancialSettings("isolated",50000,fee,TimeSpan.FromSeconds(2),FuturesCashAccountingPolicy.IntradayEsVariationMargin,1450m,1,null){CapitalPolicyVersion="StoneX.Capped15.Buffered.v1"};
  if(!valid){Assert.Throws<InvalidDataException>(()=>BacktestingNormalFinancialInfrastructure.ConfigureCashAccounting(services,container,settings));Assert.Empty(services);return;}
  BacktestingNormalFinancialInfrastructure.ConfigureCashAccounting(services,container,settings);
  using var provider=services.BuildServiceProvider();Assert.Same(provider.GetRequiredService<FuturesCashAccountingPolicy>(),container.GetInstance<FuturesCashAccountingPolicy>());
 }
 [Fact]
 public void InvalidPolicyIsRejectedBeforeReplacingAccountingDefaults()
 {
  var services=new ServiceCollection();var original=new FuturesCashAccountingPolicy(FuturesCashAccountingPolicy.LegacyPrincipal);services.AddSingleton(original);
  using var container=new Container();container.RegisterInstance(original);
  var settings=new BacktestingNormalFinancialSettings("isolated",100000,1,TimeSpan.FromSeconds(1),"unknown",50000,0,null);
  Assert.Throws<InvalidDataException>(()=>BacktestingNormalFinancialInfrastructure.ConfigureCashAccounting(services,container,settings));
  using var provider=services.BuildServiceProvider();Assert.Same(original,provider.GetRequiredService<FuturesCashAccountingPolicy>());
  Assert.Same(original,container.GetInstance<FuturesCashAccountingPolicy>());
 }
}
