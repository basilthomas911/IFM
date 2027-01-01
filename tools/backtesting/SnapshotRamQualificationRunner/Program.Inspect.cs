using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using SimpleInjector;
using Npgsql;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static async Task<int> InspectRuntimeAsync(string invocationPath,string sha256)
 {
  // Read-only diagnostic composition. Never calls a host start, schema initializer, actor,
  // capital preparation, Paper owner, source producer, submission or retirement method.
  var bytes=WorkerV2Files.Read(Path.GetFullPath(invocationPath),1048576);
  if(WorkerV2Files.Hash(bytes)!=sha256)throw new InvalidDataException("RAM.INSPECTION.INVOCATION_PIN_CHANGED");
  invocation=JsonSerializer.Deserialize<RamQualificationInvocation>(bytes,Json)??throw new InvalidDataException("Invocation required.");
  WorkerV2Files.Verify(invocation.AccessPolicy);var policy=WorkerV2Files.ReadJson<CaseAccessPolicy>(invocation.AccessPolicy.Path,1048576);
  if(policy.Subject.RunId!=invocation.RunId||policy.Subject.Generation!=invocation.Generation)throw new InvalidDataException("RAM.INSPECTION.ACCESS_OWNER_MISMATCH");
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
  access=new(policy,()=>deadline.Token.ThrowIfCancellationRequested());NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  var(prepared,run,setup)=LoadRun();var configuration=new ConfigurationManager();
  foreach(var pair in setup.Configuration(run.RunId))configuration[pair.Key]=pair.Value;
  var dsn=new NpgsqlConnectionStringBuilder(configuration["Storage:PostgresConnection"]){Options="-c default_transaction_read_only=on",ApplicationName="IFM.RAM.ReadOnlyConfigurationInspection"};
  if(dsn.Host!="127.0.0.1"||dsn.Port!=15432||dsn.Database!="ifm_ram_"+run.RunId.ToString("N"))throw new InvalidDataException("RAM.INSPECTION.EXACT_PRIVATE_DATABASE_REQUIRED");
  configuration["Storage:PostgresConnection"]=dsn.ConnectionString;
  var mutable=Path.Combine(setup.MutableRoot,run.RunId.ToString("N"));configuration["Backtesting:MutableDirectory"]=mutable;
  foreach(var pair in BacktestingRunStoragePaths.Create(mutable))configuration[pair.Key]=pair.Value;
  var payload=prepared.Payload;var first=payload.CausalSource?.Trades.First().AvailableNs??payload.ReplayRecords.First().AvailableNs;
  var clock=new ReplayTimeProvider(ReplayInputMerge.ClockInstant(first),new(run.RunId,run.Generation));
  var services=new ServiceCollection();using var container=new Container();
  services.AddSimpleInjector(container,options=>options.DisposeContainerWithServiceProvider=false);services.AddLogging();
  services.AddSingleton<IConfiguration>(configuration);services.AddSingleton(configuration);services.AddSingleton<TimeProvider>(clock);
  var environment=new InspectionEnvironment();services.AddSingleton<IHostEnvironment>(environment);services.AddSingleton(StorageWorkloadSelection.AuthenticatedFileReplay);
  CoreServiceRegistration.RegisterServices(services,configuration,NullLogger.Instance,environment,clock,new BacktestingRamFinancialActorRegistry().ImplementationTypes);
  services.RemoveAll<TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy>();
  services.AddSingleton(new TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy(0));
  var settings=ApplicationStorageConnections.CreatePostgres(dsn.ConnectionString);services.RemoveAll<IDbConnectionSettings>();services.AddSingleton<IDbConnectionSettings>(settings);
  container.Options.AllowOverridingRegistrations=true;container.RegisterInstance<IDbConnectionSettings>(settings);
  await using var provider=services.BuildServiceProvider();provider.UseSimpleInjector(container);
  var database=provider.GetRequiredService<IConfigurationDbContext>();var account=setup.FinancialSettings.Account+"-"+run.RunId.ToString("N");
  var scope=EsDailyParameterScopeModel.Create(account,setup.FinancialRecipe.FundId,setup.FinancialRecipe.PortfolioId);
  var head=await database.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(scope)),scope,deadline.Token);
  if(head.RootUnavailable||head.Assignment is not{Enabled:true} assignment||head.Root is not{Parameters:EsDailyPortfolioParameterValue rootValue} root)
   throw new InvalidDataException("RAM.INSPECTION.ACTUAL_ASSIGNED_ROOT_REQUIRED");
  var children=await database.GetExactParameterVersionsAsync(rootValue.Value.Strategies.Concat([rootValue.Value.Filter!,rootValue.Value.Guard!]).ToArray(),deadline.Token);
  if(children.Any(child=>child is null))throw new InvalidDataException("RAM.INSPECTION.ACTUAL_CHILDREN_REQUIRED");
  var bundle=new AssignedEsDailyPublicationBundle(assignment,root,children.Select(child=>child!).ToArray());
  static EsDailyField<string> Text(string text)=>EsDailyField<string>.Present(text);
  var basis=new EsDailyResolvedConfiguration{BundleId=Text(root.Reference.SetId.ToString("D")),PolicyVersion=Text(root.Reference.Version.ToString()),ContentSha256=Text(root.Reference.PayloadSha256)};
  var targets=await EsDailySnapshotWorkflowConfiguration.ResolveUntilAsync(provider,bundle,basis,prepared.SessionDate,clock.GetUtcNow().UtcDateTime,setup.Deployment.Request.Activation.FlattenUtc,deadline.Token,setup.Funding);
  var definition=await provider.GetRequiredService<IDbContextFactory>().SecuritiesDb.GetFuturesContractAsync(setup.Instrument.ContractId,deadline.Token)
   ??throw new InvalidDataException("RAM.INSPECTION.ACTUAL_SELECTED_FUTURE_DEFINITION_REQUIRED");
  var availableNs=checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);var limits=provider.GetRequiredService<EsDailyCanonicalLimits>();
  targets=targets.ToImmutableDictionary(target=>target.Key,target=>BacktestingPreparedSelectedExitConfiguration.Apply(
   prepared.Payload.StrategyTemplates.Single(template=>template.Strategy==target.Key.ToString()),
   BacktestingPreparedReferenceConfiguration.Apply(prepared.Payload.Classification,prepared.Payload.StrategyTemplates.Single(template=>template.Strategy==target.Key.ToString()),
    setup.Instrument.ContractId,EsDailySnapshotFutureDefinitionProjection.Apply(target.Value,setup.Instrument.ContractId,definition,availableNs)),preparedFillAtrConfigured:false,limits));
  Console.WriteLine(JsonSerializer.Serialize(new{Contract="RAM.ReadOnlyWorkflowConfigurationInspection.v1",run.RunId,AssignedRoot=root.Reference,
   Targets=targets.OrderBy(target=>target.Key).Select(target=>new{Strategy=target.Key,Status=target.Value.Configuration?.Status,Reason=target.Value.Configuration?.Reason}),
   Access=access.Snapshot(),ReadOnlyPostgres=true,FinancialHostStarted=false,SourceStarted=false,StrategyExecuted=false},Json));
  return targets.Count==4&&targets.Values.All(target=>target.Configuration?.Status==EsDailyFieldStatus.Present)?0:3;
 }
 sealed class InspectionEnvironment:IHostEnvironment
 {
  public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="RamReadOnlyConfigurationInspection";
  public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();
 }
}