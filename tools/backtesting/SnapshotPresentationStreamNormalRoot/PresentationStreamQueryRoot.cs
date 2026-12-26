using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
public sealed record PresentationStreamQueryRootAdmission(int Version,bool RootAdmitted,Guid RunId,long ControlGeneration,string Namespace,string EvaluationScopeId,string ProfileSha256);
/// <summary>Actual normal registration, one genuine readonly query actor, no generic service escape or strategy execution.</summary>
public sealed class PresentationStreamQueryRoot:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container injector;readonly AttemptSupervisor owner;readonly PresentationStreamQueryRootAdmission admission;
 readonly PresentationNoMarketDataCoverage unavailableMarket;readonly PresentationStreamQueryActorRegistry registry;readonly ILogger logger;readonly PresentationRootDiagnostics diagnostics;readonly object gate=new();
 readonly TaskCompletionSource lifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);Task? startup,dispose;IActorSupervisor? actors;bool stopped;
 PresentationStreamQueryRoot(ServiceProvider provider,Container injector,AttemptSupervisor owner,PresentationStreamQueryRootAdmission admission,PresentationStreamQueryActorRegistry registry,ILogger logger,PresentationNoMarketDataCoverage unavailableMarket,PresentationRootDiagnostics diagnostics){this.unavailableMarket=unavailableMarket;this.provider=provider;this.injector=injector;this.owner=owner;this.admission=admission;this.registry=registry;this.logger=logger;this.diagnostics=diagnostics;}
 public static PresentationStreamQueryRoot Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,PresentationStreamQueryRootAdmission admission,
  TimeProvider physicalClock,AttemptSupervisor owner,FinancialPrivateResourceBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified,PresentationRecordedMetadata metadata)
 {
  if(admission.Version!=1||environment.EnvironmentName!="Backtesting"||input[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.DailyFuturesProfile||input["AppSettings:Fmp:Enabled"]!="false"||admission.RunId!=owner.Identity.RunId||admission.ControlGeneration!=owner.Identity.Generation||admission.ProfileSha256!=owner.Profile.Sha256||string.IsNullOrWhiteSpace(admission.Namespace)||string.IsNullOrWhiteSpace(admission.EvaluationScopeId))throw new InvalidDataException("PRESENTATION.ROOT.EXPLICIT_NONFINANCIAL_SCOPE_REQUIRED");
  metadata.Require();if(metadata.Namespace!=admission.Namespace||metadata.EvaluationScopeId!=admission.EvaluationScopeId||Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")!="Backtesting")throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_BACKTESTING_RECORDED_SCOPE_REQUIRED");var displayClock=CreateRecordedRunClock(metadata.OriginalNanoseconds,admission.RunId,admission.ControlGeneration);var sessionAuthority=new TomasAI.IFM.Domain.MarketData.Query.FuturesMarketSessionAuthority(displayClock);
  var config=new ConfigurationManager();foreach(var p in input.AsEnumerable())config[p.Key]=p.Value;
  config["AppSettings:EsDailySnapshot:Namespace"]=admission.Namespace;config["AppSettings:EsDailySnapshot:EvaluationScopeId"]=admission.EvaluationScopeId;
  var mutable=resources.Request.Validate().MutableDirectory;config["Backtesting:MutableDirectory"]=mutable;
  foreach(var p in BacktestingRunStoragePaths.Create(mutable))config[p.Key]=p.Value;
  config["TradeBroker:Emulator:LedgerPath"]=Path.Combine(mutable,"forbidden-readonly-ui-ledger.json");
  var diagnostics=new PresentationRootDiagnostics(logger);logger=diagnostics;
  var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);
  services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton(environment);services.AddSingleton<IHostEnvironment>(environment);services.AddSingleton<TimeProvider>(displayClock);services.AddLogging(b=>b.AddProvider(diagnostics));services.AddSingleton<ILogger>(logger);injector.RegisterInstance<ILogger>(logger);
  PresentationNoMarketDataCoverage? unavailableMarket=null;
  try
  {
   CoreServiceRegistration.RegisterServices(services,config,logger,environment,displayClock);resources.Install(services,verified,owner,transport);PresentationRecordedNatsOptions.Install(services,displayClock,owner);
   unavailableMarket=new(displayClock);services.RemoveAll<TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi>();services.AddSingleton<TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi>(unavailableMarket.Api);
   services.RemoveAll<TomasAI.IFM.Domain.MarketData.Shared.IFuturesMarketSessionAuthority>();services.AddSingleton<TomasAI.IFM.Domain.MarketData.Shared.IFuturesMarketSessionAuthority>(sessionAuthority);
   var registry=new PresentationStreamQueryActorRegistry();services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
   // Explicit component composition seam: same production reader/transaction in both normal containers.
   // This is not a claim that an unmodified ordinary host automatically crosswires this service.
   var reader=new EsDailyPresentationReader(verified,new(admission.Namespace,admission.EvaluationScopeId,2000));
   services.RemoveAll<IEsDailyPresentationReader>();services.AddSingleton<IEsDailyPresentationReader>(reader);
   var old=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
   try{injector.RegisterInstance<IPostgresEventTransaction>(verified);injector.RegisterInstance<IActorRegistry>(registry);injector.RegisterInstance<IEsDailyPresentationReader>(reader);injector.RegisterInstance<TomasAI.IFM.Domain.MarketData.Shared.IFuturesMarketSessionAuthority>(sessionAuthority);injector.RegisterInstance<TimeProvider>(displayClock);injector.RegisterInstance<TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi>(unavailableMarket.Api);}finally{injector.Options.AllowOverridingRegistrations=old;}
   PresentationStreamQueryRestrictions.Close(services,injector);var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});
   try{provider.UseSimpleInjector(injector);var resolver=provider.GetRequiredService<IContainerInstance>();if(!ReferenceEquals(resolver.Resolve<IEsDailyPresentationReader>(),reader)||!ReferenceEquals(provider.GetRequiredService<IEsDailyPresentationReader>(),reader)||!ReferenceEquals(resolver.Resolve<IPostgresEventTransaction>(),verified))throw new InvalidOperationException("PRESENTATION.ROOT.READER_OR_TRANSACTION_OWNER_SPLIT");return new(provider,injector,owner,admission,registry,logger,unavailableMarket,diagnostics);}catch{provider.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
  }
  catch{unavailableMarket?.DisposeAsync().AsTask().GetAwaiter().GetResult();injector.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
 }
 internal const int MaximumRecordedClockTimers=32;
 internal static ReplayTimeProvider CreateRecordedRunClock(long originalNanoseconds,Guid runId,long controlGeneration)
 {
  if(originalNanoseconds<=0)throw new InvalidDataException("PRESENTATION.STREAM.ORIGINAL_RECORDED_TIME_REQUIRED");
  var instant=DateTimeOffset.UnixEpoch.AddTicks(checked(originalNanoseconds/100+(originalNanoseconds%100==0?0:1)));
  return new ReplayTimeProvider(instant,new ReplayGeneration(runId,controlGeneration),MaximumRecordedClockTimers);
 }
 void Require(){ObjectDisposedException.ThrowIf(stopped,this);owner.RequireAdmission();if(!admission.RootAdmitted)throw new UnauthorizedAccessException("PRESENTATION.ROOT.ACTUAL_ADMISSION_REQUIRED");}
 public Task StartAsync(CancellationToken token)
 {
  Require();lock(gate){if(startup is not null)throw new InvalidOperationException("PRESENTATION.ROOT.ONE_SHOT_START_REQUIRED");var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);startup=StartCoreAsync(start.Task,token);try{owner.TrackEstablishedEffect(startup);start.SetResult();}catch(Exception e){start.TrySetException(e);throw;}return startup;}
 }
 async Task StartCoreAsync(Task admitted,CancellationToken token)
 {
  try
  {
   await admitted.ConfigureAwait(false);Require();actors=provider.GetRequiredService<IActorSupervisor>();registry.RequireExact(actors.Container.Resolve<IActorRegistry>());if(actors.IsReady||actors.Children.Count!=0)throw new InvalidOperationException("PRESENTATION.ROOT.FRESH_QUERY_ACTOR_REQUIRED");
   owner.TrackEstablishedEffect(lifetime.Task);await owner.RunIoAsync(async ct=>
   {
    try{await ActorRuntimeStartup.StartAsync(actors,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=1},ct);return true;}
    catch(Exception actual){diagnostics.RecordActualFailure("ActualActorRuntimeStartup",actual);throw;}
   },token).ConfigureAwait(false);Require();if(!actors.IsReady||actors.Children.Count!=4)throw new InvalidOperationException("PRESENTATION.ROOT.EXACT_QUERY_ACTOR_NOT_READY");
  }
  catch(Exception actual){diagnostics.RecordActualFailure("ClosedPresentationRootStartup",actual);throw;}
 }
 public PresentationRootStartupEvidence CaptureActualStartupEvidence()=>new("PresentationRootActualStartupEvidence.v1",startup?.Status.ToString(),actors is not null,actors?.IsReady??false,(actors?.Children.Values??[]).Take(4).Select(a=>new PresentationActorStartupState(a.Id.ToString(),a.GetType().FullName??a.GetType().Name,a.IsRunning)).ToArray(),diagnostics.Capture());
 public async Task<EsDailyPresentationEnvelope> QueryThroughNormalActorAsync(GetEsDailyPresentationQuery query,CancellationToken token)
 {
  Require();if(startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)throw new InvalidOperationException("PRESENTATION.ROOT.ACTUAL_QUERY_ACTOR_NOT_STARTED");
  var result=await owner.RunIoAsync(async ct=>await provider.GetRequiredService<IActorService>().RequestAsync<EsDailyPresentationEnvelope,GetEsDailyPresentationQuery>(query,ct),token).ConfigureAwait(false);Require();
  if(!result.Success||result.Value is null)throw new InvalidOperationException("PRESENTATION.ROOT.NORMAL_QUERY_REJECTED:"+result.ErrorMessage);return result.Value;
 }
 public PresentationActualQueryTransportBinding DescribeActualStartedQueryTransport()
 {
  Require();if(startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)throw new InvalidOperationException("PRESENTATION.ROOT.ACTUAL_QUERY_ACTOR_NOT_STARTED");
  return new(actors.Children.Count,GetEsDailyPresentationQuery.Actor,actors.GetProducer(new ActorMailboxId(ActorType.Query,GetEsDailyPresentationQuery.Actor)).GetType().FullName,provider.GetRequiredService<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsProducerOptions>().Url);
 }
 public ValueTask DisposeAsync(){lock(gate){stopped=true;return new(dispose??=DisposeCoreAsync());}}
 async Task DisposeCoreAsync(){if(startup is{} work){try{await work.WaitAsync(owner.CleanupToken);}catch when(work.IsCompleted){}if(actors is not null)await actors.ShutdownAsync(owner.CleanupToken);lifetime.TrySetResult();}await unavailableMarket.DisposeAsync();await provider.DisposeAsync();await injector.DisposeAsync();}
}
public sealed record PresentationActualQueryTransportBinding(int ActorCount,string ActorName,string? ProducerType,string ConfiguredEndpoint);

