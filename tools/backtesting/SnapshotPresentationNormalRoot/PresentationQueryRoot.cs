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
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotPresentationNormalRoot;
public sealed record PresentationQueryRootAdmission(int Version,bool RootAdmitted,Guid RunId,long ControlGeneration,string Namespace,string EvaluationScopeId,string ProfileSha256);
/// <summary>Actual normal registration, one genuine readonly query actor, no generic service escape or strategy execution.</summary>
public sealed class PresentationQueryRoot:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container injector;readonly AttemptSupervisor owner;readonly PresentationQueryRootAdmission admission;
 readonly PresentationQueryActorRegistry registry;readonly ILogger logger;readonly object gate=new();
 readonly TaskCompletionSource lifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);Task? startup,dispose;IActorSupervisor? actors;bool stopped;
 PresentationQueryRoot(ServiceProvider provider,Container injector,AttemptSupervisor owner,PresentationQueryRootAdmission admission,PresentationQueryActorRegistry registry,ILogger logger){this.provider=provider;this.injector=injector;this.owner=owner;this.admission=admission;this.registry=registry;this.logger=logger;}
 public static PresentationQueryRoot Prepare(ConfigurationManager input,IHostEnvironment environment,ILogger logger,PresentationQueryRootAdmission admission,
  TimeProvider physicalClock,AttemptSupervisor owner,FinancialPrivateResourceBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified)
 {
  if(admission.Version!=1||environment.EnvironmentName!="Backtesting"||input[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.DailyFuturesProfile||input["AppSettings:Fmp:Enabled"]!="false"||admission.RunId!=owner.Identity.RunId||admission.ControlGeneration!=owner.Identity.Generation||admission.ProfileSha256!=owner.Profile.Sha256||string.IsNullOrWhiteSpace(admission.Namespace)||string.IsNullOrWhiteSpace(admission.EvaluationScopeId))throw new InvalidDataException("PRESENTATION.ROOT.EXPLICIT_NONFINANCIAL_SCOPE_REQUIRED");
  var config=new ConfigurationManager();foreach(var p in input.AsEnumerable())config[p.Key]=p.Value;
  config["AppSettings:EsDailySnapshot:Namespace"]=admission.Namespace;config["AppSettings:EsDailySnapshot:EvaluationScopeId"]=admission.EvaluationScopeId;
  var mutable=resources.Request.Validate().MutableDirectory;config["Backtesting:MutableDirectory"]=mutable;
  foreach(var p in BacktestingRunStoragePaths.Create(mutable))config[p.Key]=p.Value;
  config["TradeBroker:Emulator:LedgerPath"]=Path.Combine(mutable,"forbidden-readonly-ui-ledger.json");
  var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);
  services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton(environment);services.AddSingleton<IHostEnvironment>(environment);services.AddSingleton(physicalClock);services.AddLogging();services.AddSingleton<ILogger>(logger);
  try
  {
   CoreServiceRegistration.RegisterServices(services,config,logger,environment,physicalClock);resources.Install(services,verified,owner,transport);
   var registry=new PresentationQueryActorRegistry();services.RemoveAll<IActorRegistry>();services.AddSingleton<IActorRegistry>(registry);
   // Explicit component composition seam: same production reader/transaction in both normal containers.
   // This is not a claim that an unmodified ordinary host automatically crosswires this service.
   var reader=new EsDailyPresentationReader(verified,new(admission.Namespace,admission.EvaluationScopeId,2000));
   services.RemoveAll<IEsDailyPresentationReader>();services.AddSingleton<IEsDailyPresentationReader>(reader);
   var old=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
   try{injector.RegisterInstance<IPostgresEventTransaction>(verified);injector.RegisterInstance<IActorRegistry>(registry);injector.RegisterInstance<IEsDailyPresentationReader>(reader);}finally{injector.Options.AllowOverridingRegistrations=old;}
   PresentationQueryRestrictions.Close(services,injector);var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});
   try{provider.UseSimpleInjector(injector);var resolver=provider.GetRequiredService<IContainerInstance>();if(!ReferenceEquals(resolver.Resolve<IEsDailyPresentationReader>(),reader)||!ReferenceEquals(provider.GetRequiredService<IEsDailyPresentationReader>(),reader)||!ReferenceEquals(resolver.Resolve<IPostgresEventTransaction>(),verified))throw new InvalidOperationException("PRESENTATION.ROOT.READER_OR_TRANSACTION_OWNER_SPLIT");return new(provider,injector,owner,admission,registry,logger);}catch{provider.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
  }
  catch{injector.DisposeAsync().AsTask().GetAwaiter().GetResult();throw;}
 }
 void Require(){ObjectDisposedException.ThrowIf(stopped,this);owner.RequireAdmission();if(!admission.RootAdmitted)throw new UnauthorizedAccessException("PRESENTATION.ROOT.ACTUAL_ADMISSION_REQUIRED");}
 public Task StartAsync(CancellationToken token)
 {
  Require();lock(gate){if(startup is not null)throw new InvalidOperationException("PRESENTATION.ROOT.ONE_SHOT_START_REQUIRED");var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);startup=StartCoreAsync(start.Task,token);try{owner.TrackEstablishedEffect(startup);start.SetResult();}catch(Exception e){start.TrySetException(e);throw;}return startup;}
 }
 async Task StartCoreAsync(Task admitted,CancellationToken token)
 {
  await admitted.ConfigureAwait(false);Require();actors=provider.GetRequiredService<IActorSupervisor>();registry.RequireExact(actors.Container.Resolve<IActorRegistry>());if(actors.IsReady||actors.Children.Count!=0)throw new InvalidOperationException("PRESENTATION.ROOT.FRESH_QUERY_ACTOR_REQUIRED");
  owner.TrackEstablishedEffect(lifetime.Task);await owner.RunIoAsync(async ct=>{await ActorRuntimeStartup.StartAsync(actors,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=1},ct);return true;},token).ConfigureAwait(false);Require();if(!actors.IsReady||actors.Children.Count!=1)throw new InvalidOperationException("PRESENTATION.ROOT.EXACT_QUERY_ACTOR_NOT_READY");
 }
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
 async Task DisposeCoreAsync(){if(startup is{} work){try{await work.WaitAsync(owner.CleanupToken);}catch when(work.IsCompleted){}if(actors is not null)await actors.ShutdownAsync(owner.CleanupToken);lifetime.TrySetResult();}await provider.DisposeAsync();await injector.DisposeAsync();}
}
public sealed record PresentationActualQueryTransportBinding(int ActorCount,string ActorName,string? ProducerType,string ConfiguredEndpoint);
