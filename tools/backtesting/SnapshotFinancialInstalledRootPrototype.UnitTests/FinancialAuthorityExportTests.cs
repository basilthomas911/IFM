using Ifm.SnapshotFinancialNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot.UnitTests;
public sealed class FinancialAuthorityExportTests
{
 [Theory]
 [InlineData(1000,1000)] [InlineData(1001,1100)] [InlineData(1099,1100)]
 public void Exact_raw_cut_maps_only_to_same_instant_UTC_ceiling(long raw,long logical)
 {var cut=FinancialAuthorityExportRules.RequireCurrentCut(raw,raw);Assert.Equal(raw,cut.OriginalRawNanoseconds);Assert.Equal(logical,cut.LogicalUtcNanoseconds);}
 [Theory]
 [InlineData(1000,1001)] [InlineData(1001,1000)] [InlineData(0,0)]
 public void Different_or_absent_actual_cut_rejects(long requested,long actual)
 {Assert.Throws<InvalidDataException>(()=>FinancialAuthorityExportRules.RequireCurrentCut(requested,actual));}
 [Fact]
 public void Actual_financial_owner_is_explicit_manual_service_without_hosted_polling()
 {
  var services=new ServiceCollection();FinancialRootPreparationServices.Install(services);
  Assert.Single(services,x=>x.ServiceType==typeof(EsDailySnapshotFinancialOwner)&&x.ImplementationType==typeof(EsDailySnapshotFinancialOwner));
  Assert.Single(services,x=>x.ServiceType==typeof(EsDailySnapshotFinancialMemory));
  Assert.DoesNotContain(services,x=>x.ServiceType==typeof(IHostedService));
 }
}
