using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class PortableHistoryCompositionTests
{
 [Fact]public void ActualSelectedNormalFixtureReaderIsTheSameInstanceInBothContainersWithoutStartingApplication()
 {
  using var f=new WorkerKernelTests.Fixture();var workspace=FindWorkspace();using var preset=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(workspace,".artifacts/blocker-resolution/prepared-data/morning-bull-daily-futures-v2-case-v13/preset.json")));
  var manifest=preset.RootElement.GetProperty("HistoricalManifest");var original=File.ReadAllBytes(manifest.GetProperty("Path").GetString()!);using var rows=JsonDocument.Parse(original);
  var bindings=rows.RootElement.GetProperty("Entries").EnumerateArray().SelectMany(row=>new[]{"Trades","Warmup","OriginalProof"}.Select(prefix=>new PreparedHistoryInputBinding(row.GetProperty(prefix+"Sha256").GetString()!,new FileInfo(row.GetProperty(prefix+"Path").GetString()!).Length,row.GetProperty(prefix+"Path").GetString()!))).DistinctBy(x=>x.Sha256).ToArray();
  var path=Path.Combine(f.Root,"history-bindings.json");var document=new PortableWorkerHistoryComposition.BoundHistory(1,WorkerV2Files.Hash(original),"E:/IFM/.artifacts",f.Attempt.RunId,1,bindings);
  var pin=WorkerKernelTests.Fixture.Pin(path,JsonSerializer.SerializeToUtf8Bytes(document));f.Invocation=f.Invocation with{PreparedHistoryPathBindings=pin};f.SaveInvocation();
  using var kernel=f.Kernel();using var scope=WorkerEpochProtocolScope.Install(kernel);var generation=new ReplayGeneration(f.Attempt.RunId,1);var clock=new ReplayTimeProvider(new(2026,11,4,14,25,0,TimeSpan.Zero),generation);
  var prepared=preset.RootElement.GetProperty("PreparedHistoryFixture");var fixture=EsDailyPreparedHistoryFixture.Load(prepared.GetProperty("Path").GetString()!,prepared.GetProperty("Bytes").GetInt64(),prepared.GetProperty("Sha256").GetString()!,WorkerV2Files.Hash(original),new(2026,11,4));
  using var container=new Container();container.Options.AllowOverridingRegistrations=true;var broker=Substitute.For<ITradeBroker>();
  var services=new ServiceCollection();services.AddSimpleInjector(container,options=>options.DisposeContainerWithServiceProvider=false);services.AddSingleton(container);container.RegisterInstance(broker);container.Register<ReaderConsumer>();services.AddSingleton(fixture);services.AddSingleton<IMarketSessionCalendar>(new CmeFuturesMarketSessionCalendar());var environment=Substitute.For<IHostEnvironment>();environment.EnvironmentName.Returns("Backtesting");services.AddSingleton(environment);
  PortableWorkerHistoryComposition.Apply(services,clock,manifest.GetProperty("Path").GetString());using var provider=services.BuildServiceProvider();provider.UseSimpleInjector(container);
  var fromActor=container.GetInstance<ReaderConsumer>().Reader;var actual=provider.GetRequiredService<IEsDailyArchiveImportReader>();Assert.Same(actual,fromActor);Assert.Equal("EpochHistoryReader",actual.GetType().Name);Assert.Equal(0,fixture.Usage.CacheHits);Assert.Equal(0,fixture.Usage.HistoricalCalculations);
 }
 public sealed class ReaderConsumer(IEsDailyArchiveImportReader reader){public IEsDailyArchiveImportReader Reader{get;}=reader;}
 static string FindWorkspace(){var path=Directory.GetCurrentDirectory();while(!File.Exists(Path.Combine(path,"Directory.Build.props")))path=Path.GetDirectoryName(path)??throw new InvalidOperationException("Workspace not found");return path;}
}



