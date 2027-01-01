using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialPostgres;
using Ifm.SnapshotFinancialOwnedInvocation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;

public sealed record FinancialRootInspection(string Root,string Environment,int MicrosoftRegistrations,int InjectorRegistrations,
 string PaperOwner,string EmulatorClock,string LedgerPath,bool FinancialReadinessInferred,bool ActualOwnersInitialized);
/// <summary>Closed owning facade. No generic provider/resolver or caller-selected service override escapes.
/// Startup/actor/quote/causal preparation remains separately qualified; supplying this facade is never Ready.</summary>
public sealed partial class FinancialRootFacade:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container injector;readonly FinancialOwnedInvocationEnvelope invocation;
 readonly string actualSnapshotNamespace;
 readonly SnapshotRuntimeProfileBinding profile;readonly AttemptSupervisor owner;readonly SnapshotFinancialClock clock;
 readonly EsDailyReplayExecutionBinding replay;readonly SnapshotFinancialEmulatorClock emulatorClock;readonly string ledgerPath;readonly int microsoftCount,injectorCount;
 Ifm.SnapshotNormalEventTransport.OwnedNormalEventTransport? normalEventTransport;
 readonly FinancialRootActorRegistry registry;readonly ILogger logger;Task? startup;IActorSupervisor? actors;
 readonly SnapshotFinancialBrokerObservationContext observations;
 readonly FinancialEstablishedPostgres? establishedPostgres;readonly TomasAI.IFM.Application.Backtesting.CaseBindings.RuntimeBindingRequest originalResourceRequest;
 TomasAI.IFM.Domain.Trade.Order.Broker.Realtime.BrokerOrderObservationBridge? orderObservations;
 TomasAI.IFM.Domain.BrokerAccount.Realtime.BrokerAccountObservationBridge? accountObservations;
 readonly TaskCompletionSource brokerLifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);
 readonly TaskCompletionSource actorLifetime=new(TaskCreationOptions.RunContinuationsAsynchronously),monitorLifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);
 EsDailyPaperOwner? paper;bool monitorStarted,disposed;
 internal FinancialRootFacade(ServiceProvider provider,Container injector,FinancialOwnedInvocationEnvelope invocation,
  SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,SnapshotFinancialClock clock,EsDailyReplayExecutionBinding replay,
  SnapshotFinancialEmulatorClock emulatorClock,string ledgerPath,int microsoftCount,int injectorCount,FinancialRootActorRegistry registry,ILogger logger,SnapshotFinancialBrokerObservationContext observations,FinancialEstablishedPostgres? establishedPostgres=null,TomasAI.IFM.Application.Backtesting.CaseBindings.RuntimeBindingRequest? originalResourceRequest=null)
 {var namespaces=Ifm.SnapshotFinancialOwnedInvocation.FinancialMaterializedCaseRules.ReadTemplateSnapshots(invocation.Worker.Case).Select(x=>x.Identity.Namespace).Distinct(StringComparer.Ordinal).ToArray();if(namespaces.Length!=1)throw new InvalidDataException("FINANCIAL.ROOT.EXACT_SNAPSHOT_NAMESPACE_REQUIRED");actualSnapshotNamespace=namespaces[0];this.provider=provider;this.injector=injector;this.invocation=invocation;this.profile=profile;this.owner=owner;this.clock=clock;this.replay=replay;this.emulatorClock=emulatorClock;this.ledgerPath=ledgerPath;this.microsoftCount=microsoftCount;this.injectorCount=injectorCount;this.registry=registry;this.logger=logger;this.observations=observations;this.establishedPostgres=establishedPostgres;this.originalResourceRequest=originalResourceRequest??throw new InvalidDataException("FINANCIAL.ROOT.ORIGINAL_RESOURCE_REQUEST_REQUIRED");}
 public FinancialRootInspection Inspect(){if(captureReadinessAtScope){WriteReadinessDiagnostic("scope-after-setup-frame");captureReadinessAtScope=false;}return new("Actual CoreServiceRegistration.RegisterServices","Backtesting",microsoftCount,injectorCount,
  typeof(EsDailyPaperOwner).FullName!,typeof(SnapshotFinancialEmulatorClock).FullName!,ledgerPath,false,paper?.Ready==true);}
 async ValueTask RequireActualEffectAsync(WorkerEpochEffect effect,CancellationToken token)
 {
  if(establishedPostgres?.IsOriginalPretradeCleanupScope==true&&effect is not(WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown))throw new InvalidOperationException("FINANCIAL.ROOT.PRETRADE_CLEANUP_EFFECT_DENIED");
  await RequireOriginalAttemptEffectAsync(effect,token).ConfigureAwait(false);
 }
 // Shared original attempt identity/epoch/admission guard. Resource ownership calls
 // this only after its explicit ambient cleanup classification; it grants no SQL frame.
 async ValueTask RequireOriginalAttemptEffectAsync(WorkerEpochEffect effect,CancellationToken token)
 {
  ObjectDisposedException.ThrowIf(disposed,this);
  if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl protocol||protocol.RunId!=invocation.Subject.RunId||protocol.Generation!=invocation.Subject.ControlGeneration)
   throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ORIGINAL_WORKER_CONTROL_REQUIRED");
  protocol.RequireOriginalEnvelope(invocation,profile);
  await protocol.RequireAsync(effect,token).ConfigureAwait(false);
  if(effect is WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown)owner.CleanupToken.ThrowIfCancellationRequested();else owner.RequireAdmission();
 }
 public void BindExecutionPlan(EsDailyExecutionPlan actualPlan)
 {
  ObjectDisposedException.ThrowIf(disposed,this);
  EsDailyLegacyRouteAdmission.Require(actualPlan.CapitalPolicy?.Version,actualPlan.MaximumContracts??1);
  replay.Bind(actualPlan);
 }
 public async Task<EsDailyNativeSessionIngress> RequireActualSourceIngressAsync(CancellationToken token)
 {await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);return provider.GetRequiredService<EsDailyNativeSessionIngress>();}
 public async Task StartFinancialActorFamilyAsync(int maximumConcurrency,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);if(maximumConcurrency is <1 or >8||startup is not null)throw new InvalidOperationException("FINANCIAL.ROOT.ONE_SHOT_BOUNDED_ACTOR_START_REQUIRED");
  actors=provider.GetRequiredService<IActorSupervisor>();registry.RequireExact(actors.Container.Resolve<IActorRegistry>());
  if(actors.IsReady||actors.Children.Count!=0)throw new InvalidOperationException("FINANCIAL.ROOT.FRESH_ACTOR_SUPERVISOR_REQUIRED");
  normalEventTransport=new(actors,provider.GetRequiredService<TomasAI.IFM.Shared.EventModelActor.Contracts.IJSActorConsumer>(),owner,registry,clock,originalResourceRequest,provider.GetRequiredService<TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts.INatsJetStreamConsumerOptions>());
  await normalEventTransport.StartBeforeActorsAsync(token).ConfigureAwait(false);
  owner.TrackEstablishedEffect(actorLifetime.Task);startup=ActorRuntimeStartup.StartAsync(actors,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=maximumConcurrency},token).AsTask();
  owner.TrackEstablishedEffect(startup);await startup.WaitAsync(token).ConfigureAwait(false);
  var bootstrap=ActorSystemBootstrap.For(actors);bootstrap.Complete();await bootstrap.ActivateAsync(token).ConfigureAwait(false);if(!bootstrap.BusinessIsActive)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ACTOR_BUSINESS_BOOTSTRAP_REQUIRED");
  var actual=actors.Children.Values.Select(x=>x.GetType()).ToArray();if(!actors.IsReady||actual.Length!=registry.ImplementationTypes.Length||!actual.ToHashSet().SetEquals(registry.ImplementationTypes))throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ACTOR_FAMILY_MISMATCH");
 }
 public async Task InitializePaperAndMonitorAsync(AssignedEsDailyPublicationBundle actualBundle,EsDailySessionEntityId actualSession,
  DateTime openUtc,DateTime flattenUtc,FinancialNativeSourceOwners actualNativeSource,CancellationToken token)
 {
  if(actualBundle.Root?.Parameters is EsDailyPortfolioParameterValue portfolio)
   EsDailyLegacyRouteAdmission.Require(portfolio.Value.ContractCapitalPolicyVersion,portfolio.Value.MaximumContracts);
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(actualSession.Contract!=invocation.Subject.Contract||actualSession.ScopeId!=invocation.Subject.RunId||actualNativeSource.ObservedEpoch.HasUnconfirmedFrame||
   !actualNativeSource.ObservedEpoch.Acknowledged.Any(x=>x.OriginalAssociations.Any(a=>a.Committed.Session==actualSession&&a.Committed.JournalEpoch==invocation.Subject.SourceJournalEpoch)))
   throw new InvalidDataException("FINANCIAL.ROOT.ACTUAL_COMMITTED_PREFIX_REQUIRED_BEFORE_PAPER_MONITOR");
  replay.BindSnapshotSource(actualSession,invocation.Subject.SourceJournalEpoch,actualNativeSource.ReadLimits);
  // Trusted host preparation does not grant worker dispatch or order effects.
  FinancialRootWorkflowStartup.Bind(provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor.IntrinsicTimeStrategyWorkflowOptions>(),clock,FinancialRootBrokerResolution.Resolve(injector,invocation.Subject.AccountId));
  paper??=provider.GetRequiredService<EsDailyPaperOwner>();
  await owner.RunIoAsync(async ct=>{await paper.EnsureSnapshotAsync(actualBundle,actualSession,openUtc,flattenUtc,ct);return true;},token).ConfigureAwait(false);
  if(!paper.Ready)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PAPER_OWNER_NOT_READY");
  if(!monitorStarted){owner.TrackEstablishedEffect(monitorLifetime.Task);await paper.StartAsync(token).ConfigureAwait(false);monitorStarted=true;}
  WriteReadinessDiagnostic("initialized-paper-monitor");
 }
 public async Task StartBrokerObservationOwnersAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(actors?.IsReady!=true||orderObservations is not null||clock.ReplayFrameId is null)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ACTOR_AND_CAUSAL_STARTUP_FRAME_REQUIRED");
  orderObservations=injector.GetInstance<TomasAI.IFM.Domain.Trade.Order.Broker.Realtime.BrokerOrderObservationBridge>();
  accountObservations=injector.GetInstance<TomasAI.IFM.Domain.BrokerAccount.Realtime.BrokerAccountObservationBridge>();
  owner.TrackEstablishedEffect(brokerLifetime.Task);
  var diagnostic=new FinancialBrokerObservationStartupDiagnostics();
  try
  {
   await owner.RunIoAsync(async ct=>
   {
    var broker=FinancialRootBrokerResolution.Resolve(injector,invocation.Subject.AccountId);
    if(!ReferenceEquals(broker.ReplayObservationContext,observations))throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_ACCOUNT_OBSERVATION_CONTEXT_REQUIRED");
    var initial=await broker.ResynchronizeAccountAsync(ct).ConfigureAwait(false);
    if(!initial.Complete||initial.AccountAlias!=invocation.Subject.AccountId)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_COMPLETE_INITIAL_ACCOUNT_REQUIRED");
    // Register the real read under the original setup frame. Only the ordinary bridge's
    // successful event publication may complete this deferred receipt.
    observations.RequestAccountRefresh(initial.Generation,initial.SourceSequence);
    await orderObservations.StartAsync().ConfigureAwait(false);await accountObservations.StartAsync().ConfigureAwait(false);
    while(!accountObservations.IsHealthy)
    {
     if(diagnostic.Observe(accountObservations.LastFailure))
      WorkerV2Files.WriteImmutable(Path.Combine(invocation.Worker.MutableDirectory,"broker-observer-first-failure.json"),diagnostic.Capture(accountObservations.IsHealthy,accountObservations.ConfirmedSnapshots));
     ct.ThrowIfCancellationRequested();await Task.Delay(25,ct).ConfigureAwait(false);
    }
    return true;
   },token).ConfigureAwait(false);
  }
  catch(Exception primary)
  {
   diagnostic.Observe(accountObservations.LastFailure);var actual=diagnostic.Capture(accountObservations.IsHealthy,accountObservations.ConfirmedSnapshots);
   primary.Data["ActualBrokerObservationStartup"]=System.Text.Json.JsonSerializer.Serialize(actual);
   try{WorkerV2Files.WriteImmutable(Path.Combine(invocation.Worker.MutableDirectory,"broker-observer-startup-failure.json"),actual);}
   catch(Exception secondary){primary.Data["BrokerObservationDiagnosticFailure"]=secondary.ToString();}
   throw;
  }
 }
 public async Task<IEsDailySnapshotProtectionAdmission> RequireActualProtectionAdmissionAsync(FinancialNativeSourceOwners source,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);if(paper is null||!monitorStarted)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PAPER_MONITOR_REQUIRED");
  var actual=source.CreateProtectionAdmissionAfterCommittedPrefix(replay,paper);if(actualOpeningProtection is not null)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_OPENING_PROTECTION_ONE_SHOT");actualOpeningProtection=actual;return actual;
 }
 public async Task CompleteFlatPaperAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);if(paper is null)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PAPER_OWNER_REQUIRED");
  if(FinancialPaperEofCompletion.AlreadyCompleted(invocation.Subject,replay.Plan,paper.ReplayEvidence,paper.ActiveGrant is null))return;
  await paper.CompleteReplayAsync(token).ConfigureAwait(false);
 }
 public EsDailySingleActorEvidence ReadActualRetiredFinancialEvidence()
 {
  ObjectDisposedException.ThrowIf(disposed,this);
  return paper?.ReplayEvidence is{Retired:true} evidence?evidence:throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_RETIRED_EVIDENCE_UNAVAILABLE");
 }
 public async ValueTask DisposeAsync()
 {
  if(disposed)return;
  if(paper is not null&&!actualPretradeRetired&&paper.ReplayEvidence is not{Retired:true})throw new InvalidOperationException("FINANCIAL.ROOT.UNRECONCILED_PAPER_RESOURCES_MUST_BE_RETAINED");
  if(observations.Inspect() is{UnsettledOrders:>0} or{UnsettledAccounts:>0})throw new InvalidOperationException("FINANCIAL.ROOT.UNJOINED_BROKER_CALLBACKS_MUST_BE_RETAINED");
  if(monitorStarted){await paper!.StopAsync(owner.CleanupToken).ConfigureAwait(false);monitorStarted=false;monitorLifetime.TrySetResult();}
  if(orderObservations is not null){await orderObservations.StopAsync().ConfigureAwait(false);await accountObservations!.StopAsync().ConfigureAwait(false);brokerLifetime.TrySetResult();}
  if(startup is not null){try{await startup.WaitAsync(owner.CleanupToken).ConfigureAwait(false);}catch when(startup.IsCompleted){}await actors!.ShutdownAsync(owner.CleanupToken).ConfigureAwait(false);actorLifetime.TrySetResult();}
  if(nativeLifetimeAttachment is{} attached){FinancialNativeEstablishedLifetime? actual=null;try{actual=await attached.WaitAsync(owner.CleanupToken).ConfigureAwait(false);}catch when(attached.IsCompleted){_=attached.Exception;}if(actual is not null){await actual.ActualExit.WaitAsync(owner.CleanupToken).ConfigureAwait(false);await actual.DisposeAsync().ConfigureAwait(false);}}
  if(auditStarted&&!auditStopped)await StopSnapshotAuditAsync(owner.CleanupToken).ConfigureAwait(false);
  await provider.DisposeAsync().ConfigureAwait(false);await injector.DisposeAsync().ConfigureAwait(false);DisposeReadinessConsumedPackage();disposed=true;
 }
}


