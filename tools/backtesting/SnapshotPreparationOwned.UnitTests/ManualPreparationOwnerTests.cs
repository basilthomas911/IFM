using Ifm.SnapshotPreparedHistoryNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
public sealed class ManualPreparationOwnerTests
{
 [Fact]public async Task Genuine_manual_refresh_owner_survives_host_stripping_without_starting_a_poller()
 {
  var s=new ServiceCollection();s.AddSingleton<IConfiguration>(new ConfigurationManager());s.AddSingleton(Substitute.For<IMarketSessionCalendar>());s.AddSingleton<TimeProvider>(TimeProvider.System);s.AddLogging();s.AddSingleton<IHostedService>(_=>throw new Exception("POISON_HOST_MUST_NOT_RESOLVE"));PreparedManualOwningServices.Install(s);using var injector=new Container();PreparedRootRestrictions.Close(s,injector);await using var p=s.BuildServiceProvider();var owner=p.GetRequiredService<EsDailySnapshotPreparationOwner>();Assert.Null(owner.ExecuteTask);Assert.Same(p.GetRequiredService<EsDailySnapshotPreparationMemory>(),p.GetRequiredService<EsDailySnapshotPreparationMemory>());Assert.Empty(p.GetServices<IHostedService>());
 }
}

