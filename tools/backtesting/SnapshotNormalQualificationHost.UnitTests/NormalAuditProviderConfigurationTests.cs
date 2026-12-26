using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Framework.MarketData.FinancialModelingPrep;
public sealed class NormalAuditProviderConfigurationTests
{
 [Fact] public void ExplicitClosedConfigurationRegistersActualProviderWithoutAnyApiKey()
 {
  var c=new ConfigurationManager();NormalAuditComponentConfiguration.ApplyProviders(c,new(false));
  var services=new ServiceCollection();services.AddFinancialModelingPrepMarketData(o=>{o.Enabled=c.GetValue<bool>("AppSettings:Fmp:Enabled");o.ApiKeyEnvironmentVariable="IFM_ABSENT_"+Guid.NewGuid().ToString("N");});
  using var provider=services.BuildServiceProvider();Assert.False(provider.GetRequiredService<FinancialModelingPrepOptions>().Enabled);
 }
 [Fact] public void MissingOrEnabledProviderPolicyIsNotSilentlyDefaulted()
 {
  Assert.Throws<InvalidDataException>(()=>NormalAuditComponentConfiguration.ApplyProviders(new(),null!));
  Assert.Throws<InvalidDataException>(()=>NormalAuditComponentConfiguration.ApplyProviders(new(),new(true)));
 }
}
