using Ifm.SnapshotFinancialNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed class FinancialRunOwnedNativeInputTests
{
 [Fact] public async Task Original_bound_queue_has_no_live_recovery_or_historical_lane_and_construction_opens_no_files()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var root=Path.Combine(Path.GetTempPath(),"ifm-fresh-input-"+Guid.NewGuid().ToString("N"));var services=new ServiceCollection();
  var directory=FinancialRunOwnedNativeInput.Install(services,root,f.Clock,f.Owner,f.Work);
  Assert.Equal(Path.Combine(root,"financial","es-daily-native-inputs"),directory);
  await using var provider=services.BuildServiceProvider();var queue=provider.GetRequiredService<EsDailyNativeInputQueue>();
  Assert.Same(queue,provider.GetRequiredService<EsDailyNativeInputQueue>());Assert.False(new EsDailyInputRecoveryJournal(queue).Enabled);
  await using var routing=new EsDailyNativeRecovery(queue,f.Clock,new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar());
  Assert.Null(routing.Historical);Assert.False(Directory.Exists(root));
 }
 [Fact] public async Task Foreign_clock_and_relative_root_are_rejected_before_any_queue_is_composed()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();await using var other=new FinancialFrameLeaseTests.Fixture();var services=new ServiceCollection();
  Assert.Throws<InvalidDataException>(()=>FinancialRunOwnedNativeInput.Install(services,"relative",f.Clock,f.Owner,f.Work));
  var original=Assert.Throws<InvalidDataException>(()=>FinancialRunOwnedNativeInput.Install(services,Path.GetTempPath(),other.Clock,f.Owner,f.Work));
  Assert.Equal("FINANCIAL.CAUSAL.ORIGINAL_OWNER_REQUIRED",original.Message);Assert.Empty(services);
 }
 [Fact] public async Task Existing_input_directory_is_never_opened_as_recovered_state()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var root=Path.Combine(Path.GetTempPath(),"ifm-existing-input-"+Guid.NewGuid().ToString("N"));var services=new ServiceCollection();
  var directory=FinancialRunOwnedNativeInput.Install(services,root,f.Clock,f.Owner,f.Work);Directory.CreateDirectory(directory);
  await using var provider=services.BuildServiceProvider();Assert.Throws<InvalidDataException>(()=>provider.GetRequiredService<EsDailyNativeInputQueue>());Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
 }
}
