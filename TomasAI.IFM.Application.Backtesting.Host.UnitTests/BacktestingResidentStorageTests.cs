using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentStorageTests
{
 internal static BacktestingHostOptions Options()=>new(2,Path.GetFullPath("."),@"E:\IFM\Backtesting",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TomasAI","IFM","StackOwnership"),"","","","",null,"","",Path.GetFullPath("token"),15101,[],TimeSpan.Zero,TimeSpan.FromSeconds(10),ExecutionProfile:"ResidentInMemory",PreparedStoreConnectionEnvironmentVariable:"IFM_BS03_TEST_POSTGRES");
 [Fact] public async Task Configured_storage_is_lazy_and_api_owned_without_connecting_or_installing()
 {
  var services=new ServiceCollection();var reads=0;var setup=BacktestingResidentHost.ConfigureServices(services,Options(),_=>{reads++;return "Host=127.0.0.1;Port=1;Database=ifm_backtest_control;Username=fixture;Timeout=1;Pooling=false";});
  Assert.True(setup.Configured);Assert.Null(setup.Error);Assert.Equal(1,reads);
  await using var provider=services.BuildServiceProvider();Assert.IsType<BacktestingPreparedStore>(provider.GetRequiredService<IBacktestingPreparedStore>());Assert.NotNull(provider.GetRequiredService<NpgsqlDataSource>());
  Assert.Null(provider.GetService<BacktestingControlRuntime>());Assert.Null(provider.GetService<IBacktestingWorkerProcess>());
 }
 [Fact] public async Task Missing_configured_environment_reports_load_failure_without_preparation()
 {
  var services=new ServiceCollection();var setup=BacktestingResidentHost.ConfigureServices(services,Options(),_=>null);Assert.False(setup.Configured);
  await using var provider=services.BuildServiceProvider();await BacktestingResidentHost.LoadPreparedAsync(provider,setup,default);
  Assert.Null(provider.GetService<IBacktestingPreparedStore>());Assert.Null(provider.GetRequiredService<BacktestingPreparedResidentLoader>().Current);Assert.Equal("BACKTEST.PREPARED.STORE_CONNECTION_REQUIRED",provider.GetRequiredService<BacktestingPreparedResidentLoader>().Status().UnavailableReason);Assert.False(provider.GetRequiredService<BacktestingResidentSession>().Status().CanStart);
 }
 [Theory][InlineData("not a connection string","BACKTEST.PREPARED.STORE_CONNECTION_INVALID")][InlineData("Host=127.0.0.1;Database=development","BACKTEST.PREPARED.DEDICATED_CONTROL_DATABASE_REQUIRED")]
 [InlineData("Database=ifm_backtest_control","BACKTEST.PREPARED.STORE_CONNECTION_INVALID")]
 public async Task Invalid_or_wrong_database_configuration_never_registers_a_store(string connection,string reason)
 {
  var services=new ServiceCollection();var setup=BacktestingResidentHost.ConfigureServices(services,Options(),_=>connection);Assert.False(setup.Configured);Assert.Equal(reason,setup.Error);await using var p=services.BuildServiceProvider();Assert.Null(p.GetService<IBacktestingPreparedStore>());
 }
 [Fact] public async Task Trusted_import_catalog_registration_never_reads_its_payload_file()
 {
  var options=Options() with{PreparedStoreConnectionEnvironmentVariable=null,PreparedImports=[new("pinned-input",Path.GetFullPath("nonexistent-never-opened.json"),123,new string('a',64))]};BacktestingHostProfile.Validate(options);
  var services=new ServiceCollection();var setup=BacktestingResidentHost.ConfigureServices(services,options,_=>throw new InvalidOperationException("No environment lookup required"));await using var p=services.BuildServiceProvider();Assert.IsType<BacktestingPreparedTrustedFileCatalog>(Assert.Single(p.GetServices<IBacktestingPreparedInputPreparer>()));await BacktestingResidentHost.LoadPreparedAsync(p,setup,default);Assert.Null(p.GetRequiredService<BacktestingPreparedResidentLoader>().Current);
 }
 [Fact] public void Connection_environment_is_secret_shaped_and_removed_from_ui_children()
 {
  var options=Options();BacktestingHostProfile.Validate(options);Assert.True(BacktestingChildEnvironment.IsSensitive(options.PreparedStoreConnectionEnvironmentVariable!));Assert.Throws<InvalidDataException>(()=>BacktestingHostProfile.Validate(options with{PreparedStoreConnectionEnvironmentVariable="IFM_ORDINARY_VALUE"}));
 }
}
