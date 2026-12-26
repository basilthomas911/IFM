using Ifm.SnapshotPreparedHistoryOwner;
using Ifm.SnapshotNormalEventTransport;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
/// <summary>Closed metadata-only normal facade. No general resolver, financial command or evaluator escapes.</summary>
public sealed partial class PreparedHistoryRootFacade:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container injector;readonly PreparedHistoryRootAdmission admission;readonly TimeProvider clock;readonly AttemptSupervisor owner;readonly PreparedReadOnlySourceScope sources;readonly PinnedOriginalPreparedArchiveReader reader;readonly PreparedHistoryAssignedOnlyGate gate;readonly PreparedHistoryActorRegistry registry;readonly ILogger logger;
 readonly RuntimeBindingRequest originalRequest;OwnedNormalEventTransport? normalEvents;
 readonly object lifecycleGate=new();readonly TaskCompletionSource lifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);Task? startup,dispose;NormalPreparedHistorySetupReceipt? actualImport;EsDailyDeploymentId? requestedDeployment;IActorSupervisor? actors;bool stopped;
 internal PreparedHistoryRootFacade(ServiceProvider provider,Container injector,PreparedHistoryRootAdmission admission,TimeProvider clock,AttemptSupervisor owner,PreparedReadOnlySourceScope sources,PinnedOriginalPreparedArchiveReader reader,PreparedHistoryAssignedOnlyGate gate,PreparedHistoryActorRegistry registry,ILogger logger,RuntimeBindingRequest originalRequest)
 {this.provider=provider;this.injector=injector;this.admission=admission;this.clock=clock;this.owner=owner;this.sources=sources;this.reader=reader;this.gate=gate;this.registry=registry;this.logger=logger;this.originalRequest=originalRequest;}
 void Require()
 {
  ObjectDisposedException.ThrowIf(stopped,this);owner.RequireAdmission();sources.RequireCurrent();
  if(!admission.RootAdmitted||clock is not IMessageFrameClockIdentity{ReplayFrameId:not null} identity||identity.RunId!=admission.RunId||identity.Generation!=admission.ClockGeneration)throw new UnauthorizedAccessException("PREPARED.ROOT.ACTUAL_ADMISSION_AND_CAUSAL_FRAME_REQUIRED");
 }
 public Task StartAsync(int maximumConcurrency,CancellationToken token)
 {
  Require();if(maximumConcurrency is <1 or >8)throw new InvalidOperationException("PREPARED.ROOT.FINITE_ONE_SHOT_START_REQUIRED");
  lock(lifecycleGate)
  {
   if(startup is not null)throw new InvalidOperationException("PREPARED.ROOT.FINITE_ONE_SHOT_START_REQUIRED");
   var admitted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
   startup=StartCoreAsync(maximumConcurrency,admitted.Task,token);
   // No schema/subscription effect begins until the exact task has reserved original-owner capacity.
   try{owner.TrackEstablishedEffect(startup);admitted.SetResult();}catch(Exception error){admitted.TrySetException(error);throw;}
   return startup;
  }
 }
 async Task StartCoreAsync(int maximumConcurrency,Task admitted,CancellationToken token)
 {
  await admitted.ConfigureAwait(false);Require();
  var db=provider.GetRequiredService<IDbContextFactory>();await owner.RunIoAsync(async ct=>{ct.ThrowIfCancellationRequested();await db.EventSourceSchema.CreateAllAsync();await db.SequenceIdSchema.CreateAllAsync();await db.ReferenceSchema.CreateAllAsync();await db.ConfigurationSchema.CreateAllAsync();await db.SecuritiesSchema.CreateAllAsync();return true;},token).ConfigureAwait(false);
  Require();actors=provider.GetRequiredService<IActorSupervisor>();registry.RequireExact(actors.Container.Resolve<IActorRegistry>());if(actors.IsReady||actors.Children.Count!=0)throw new InvalidOperationException("PREPARED.ROOT.FRESH_ACTORS_REQUIRED");
  normalEvents=new(actors,provider.GetRequiredService<IJSActorConsumer>(),owner,registry,clock,originalRequest,provider.GetRequiredService<INatsJetStreamConsumerOptions>());await normalEvents.StartBeforeActorsAsync(token);
  owner.TrackEstablishedEffect(lifetime.Task);
  await owner.RunIoAsync(async ct=>{await ActorRuntimeStartup.StartAsync(actors,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=maximumConcurrency},ct).ConfigureAwait(false);return true;},token).ConfigureAwait(false);Require();ResolveActualFacadeServicesBeforeImport();
 }
 public async Task<NormalPreparedHistorySetupReceipt> ImportAndPublishAssignedAsync(NormalPreparedHistorySetupInput input,CancellationToken token)
 {
  Require();if(startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true||input.RunId!=admission.RunId||input.ControlGeneration!=admission.ControlGeneration||input.ClockGeneration!=admission.ClockGeneration||!ReferenceEquals(provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.IEsDailyArchiveImportReader>(),reader)||!ReferenceEquals(provider.GetRequiredService<IEsDailyDeploymentActivationGate>(),gate))throw new InvalidOperationException("PREPARED.ROOT.EXACT_INSTALLED_NORMAL_OWNERS_REQUIRED");
  requestedDeployment=input.DeploymentTemplate.EntityId;
  var setup=new NormalPreparedHistorySetupOwner(clock,provider.GetRequiredService<IActorService>(),provider.GetRequiredService<IEventSourceActorDbContext>(),provider.GetRequiredService<IDbContextFactory>(),provider.GetRequiredService<IMarketSessionCalendar>(),gate,provider.GetRequiredService<IEsDailyDeploymentEffects>(),reader);
  var actual=await setup.ImportAndPublishAssignedAsync(input,sources,owner,token).ConfigureAwait(false);actualImport=actual;return actual;
 }
 public ValueTask DisposeAsync(){lock(lifecycleGate){stopped=true;return new(dispose??=DisposeCoreAsync());}}
 async Task DisposeCoreAsync()
 {
  if(startup is{} work){try{await work.WaitAsync(owner.CleanupToken);}catch when(work.IsCompleted){}if(actors is not null)await actors.ShutdownAsync(owner.CleanupToken);if(normalEvents is not null)await normalEvents.StopAsync(owner.CleanupToken);lifetime.TrySetResult();}
  await provider.DisposeAsync();await injector.DisposeAsync();
 }
}
