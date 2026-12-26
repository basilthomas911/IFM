using Ifm.SnapshotPreparedHistoryNormalRoot;
using Ifm.SnapshotNormalEventTransport;
using Ifm.SnapshotPreparedHistoryOwner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.Workloads;
public sealed class FullPreparedDescriptorTests
{
 sealed class Environment:IHostEnvironment{public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="ControlledRegistrationOnly";public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
 [Fact]public async Task Actual_public_core_and_closed_role_declare_all_23_facade_dependencies_before_any_resolution()
 {
  var path=Path.Combine(Path.GetTempPath(),"ifm-prepared-registration-only-"+Guid.NewGuid().ToString("N"));var c=new ConfigurationManager();c[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;c["AppSettings:Fmp:Enabled"]="false";c["TradeBroker:Emulator:LedgerPath"]=Path.Combine(path,"forbidden-ledger.json");c["TradeBroker:Emulator:AccountAlias"]="ControlledNoOpen";c["Backtesting:MutableDirectory"]=path;foreach(var v in BacktestingRunStoragePaths.Create(path))c[v.Key]=v.Value;var s=new ServiceCollection();await using var injector=new Container();s.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);s.AddSingleton<IConfiguration>(c);s.AddSingleton(c);s.AddSingleton<IHostEnvironment>(new Environment());s.AddSingleton<TimeProvider>(TimeProvider.System);s.AddLogging();s.AddSingleton<ILogger>(NullLogger.Instance);
  CoreServiceRegistration.RegisterServices(s,c,NullLogger.Instance,new Environment(),TimeProvider.System);OwnedNormalEventTransport.Install(s);PreparedManualOwningServices.Install(s);
  // Only the descriptor is inspected. Production installs its actual held-file reader/gate;
  // this explicit poison cannot return Ready or perform a read and is never resolved here.
  s.AddSingleton<IEsDailyArchiveImportReader>(_=>throw new Exception("CONTROLLED_DESCRIPTOR_ONLY_NO_READER"));s.AddSingleton<IEsDailyDeploymentActivationGate>(new PreparedHistoryAssignedOnlyGate(Guid.NewGuid()));PreparedRootRestrictions.Close(s,injector);
  var required=PreparedFacadeServiceGraph.RequiredTypes();Assert.Equal(23,required.Length);Assert.Empty(required.Where(type=>!s.Any(d=>d.ServiceType==type)).Select(t=>t.FullName));var policy=Assert.IsType<PricingSourceClockPolicy>(Assert.Single(s,d=>d.ServiceType==typeof(PricingSourceClockPolicy)).ImplementationInstance);Assert.Equal(0,policy.MaximumLeadMilliseconds);Assert.DoesNotContain(s,d=>d.ServiceType==typeof(IHostedService));Assert.False(Directory.Exists(path));
 }
}

