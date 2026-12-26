using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeJournalRoot;

public sealed record NativeJournalSourceScope(Guid RunId,long Generation,Guid NativeEpoch,Guid JournalEpoch,
 EsDailySessionEntityId Session,EsDailyJournalReadLimits ReadLimits,int MaximumAssembledEvents,long MaximumAssembledEncodedBytes);
public sealed record NativeJournalSourceActivation(Guid ActualActivationCommandId,long ActualCommittedRevision,
 string Contract,DateOnly ValueDate,Guid NativeEpoch,Guid JournalEpoch,string Mode,bool FinancialReady=false);

/// <summary>Owning source-only lifecycle over genuine public-root ports. The closed Root still owns
/// W04 resource authentication, process supervision and admission; constructing this is not startup.</summary>
public sealed class NativeJournalSourceActorOwner:IAsyncDisposable
{
 readonly IActorSupervisor actors;readonly IActorService requests;readonly IDbContextFactory databases;
 readonly IMarketSessionCalendar calendar;readonly AttemptSupervisor owner;readonly ReplayTimeProvider clock;
 readonly NativeJournalActorRegistry registry;readonly NativeJournalSourceScope scope;readonly ILogger logger;
 readonly EsDailySourceReadStore sources;EsDailyIndicatorReceiptReader? ingressIndicators;EsDailyNativeSessionIngress? factsIngress;bool cursorIssued;Task? startup,originalStartupWork,cleanup;readonly TaskCompletionSource actorLifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);bool actorsEntered;bool invoked,retired;EsDailySessionDefinition? activated;
 public NativeJournalSourceActorOwner(IActorSupervisor actors,IActorService requests,IDbContextFactory databases,
  IMarketSessionCalendar calendar,AttemptSupervisor owner,ReplayTimeProvider clock,NativeJournalActorRegistry registry,
  NativeJournalSourceScope scope,ILogger logger)
 {
  scope.ReadLimits.Validate();registry.RequireExact(actors);
  if(scope.MaximumAssembledEvents is <1 or >65536||scope.MaximumAssembledEncodedBytes is <1 or >134217728||scope.MaximumAssembledEncodedBytes>owner.Profile.OriginalRetentionBytes)throw new InvalidDataException("NATIVE.JOURNAL.EXPLICIT_SOURCE_MATERIAL_BOUNDS_REQUIRED");
  if(owner.Identity.RunId!=scope.RunId||owner.Identity.Generation!=scope.Generation||clock.Identity.RunId!=scope.RunId||
   clock.Identity.Generation!=scope.Generation||clock.WorkerGenerationId!=scope.NativeEpoch||scope.NativeEpoch==Guid.Empty||scope.JournalEpoch==Guid.Empty||
   scope.Session.ScopeId!=scope.RunId||!scope.Session.HistoryId.IsValid||scope.Session.SourceLineage!="RawWithInitialBarCalibration.v1")
   throw new InvalidDataException("NATIVE.JOURNAL.ORIGINAL_SOURCE_CLOCK_SCOPE_REQUIRED");
  this.actors=actors;this.requests=requests;this.databases=databases;this.calendar=calendar;this.owner=owner;this.clock=clock;this.registry=registry;this.scope=scope;this.logger=logger;sources=new(databases.ActorEventSourceDb);
 }
 public Task<NativeJournalSourceActivation> InitializeAsync(FuturesContractV3ReadModel actualNativeDefinition,CancellationToken token)
 {
  owner.RequireAdmission();if(invoked||retired)throw new InvalidOperationException("NATIVE.JOURNAL.ONE_SHOT_SOURCE_START");invoked=true;
  var pending=owner.RunIoAsync(ct=>{var original=InitializeCoreAsync(actualNativeDefinition,ct);originalStartupWork=original;return original;},token);startup=pending;return pending;
 }
 async Task<NativeJournalSourceActivation> InitializeCoreAsync(FuturesContractV3ReadModel actual,CancellationToken token)
 {
  if(clock.ReplayFrameId is null||actual.ContractId!=scope.Session.Contract||actual.Symbol!="ES"||actual.Currency!="USD"||actual.Multiplier!="50"||
   actual.SecurityType is not("Futures" or "FUT")||actors.IsReady||actors.Children.Count!=0||!calendar.IsTradingDate(scope.Session.Date))
   throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_DEFINITION_AND_FRESH_SOURCE_REQUIRED");
  await owner.RunIoAsync(async ct=>{
   await databases.EventSourceSchema.CreateAllAsync();await databases.SequenceIdSchema.CreateAllAsync();await databases.SecuritiesSchema.CreateAllAsync();
   await databases.SecuritiesDb.InsertFuturesContractAsync(actual);return true;},token).ConfigureAwait(false);
  token.ThrowIfCancellationRequested();if(retired)throw new InvalidOperationException("NATIVE.JOURNAL.RETIRED_BEFORE_ACTOR_START");
  owner.TrackEstablishedEffect(actorLifetime.Task);actorsEntered=true;await ActorRuntimeStartup.StartAsync(actors,logger,new ActorRuntimeStartupOptions{MaximumConcurrency=2},token).ConfigureAwait(false);
  if(!actors.IsReady||!actors.Children.Values.Select(a=>a.GetType()).ToHashSet().SetEquals(registry.ImplementationTypes))throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_SOURCE_FAMILY_MISMATCH");
  var bootstrap=ActorSystemBootstrap.For(actors);bootstrap.Complete();await bootstrap.ActivateAsync(token).ConfigureAwait(false);
  if(!bootstrap.BusinessIsActive)throw new InvalidOperationException("NATIVE.JOURNAL.SOURCE_NOT_ACTIVE");
  if(await sources.SessionAsync(scope.Session,token).ConfigureAwait(false)is not null)throw new InvalidDataException("NATIVE.JOURNAL.FRESH_SOURCE_SESSION_REQUIRED");
  var date=scope.Session.Date;var command=NativeJournalSourceActivationFactory.Create(scope,calendar);
  MessageOrigins.Capture(command,clock);var reply=await requests.RequestAsync<ActivateEsDailySessionCommand,EsDailySessionEntityId>(command,token).ConfigureAwait(false);
  if(!reply.Success)throw new InvalidDataException("NATIVE.JOURNAL.NORMAL_ACTIVATION_REJECTED:"+reply.ErrorMessage);
  activated=await sources.SessionAsync(scope.Session,token).ConfigureAwait(false)??throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_ACTIVATION_NOT_OBSERVED");
  if(activated.Revision<=0||!activated.Activation.CaptureOnly||activated.Activation.SourceEpoch!=scope.JournalEpoch||activated.LastOrdinal!=0)throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_ACTIVATION_SCOPE_MISMATCH");
  return new(command.CommandId,activated.Revision,scope.Session.Contract,date,scope.NativeEpoch,scope.JournalEpoch,"CaptureOnly.RawSource.NoEntry.NoIndicatorReadiness");
 }
 public Exception? OriginalSourceFailure=>originalStartupWork is{IsFaulted:true}?originalStartupWork.Exception!.Flatten().InnerExceptions[0]:startup is{IsFaulted:true}?startup.Exception!.Flatten().InnerExceptions[0]:null;
 public EsDailySessionDefinition ActualActivatedSource=>activated??throw new InvalidOperationException("NATIVE.JOURNAL.ACTUAL_ACTIVATION_REQUIRED");
 public Task<EsDailySessionDefinition> ReadActualCommittedSourceAsync(CancellationToken token)
 {
  _=ActualActivatedSource;owner.RequireAdmission();return owner.RunIoAsync(async ct=>await sources.SessionAsync(scope.Session,ct).ConfigureAwait(false)??throw new InvalidDataException("NATIVE.JOURNAL.COMMITTED_SOURCE_DISAPPEARED"),token);
 }
 public EsDailyNativeSessionIngress CreateActualFactsOnlyIngress()
 {
  _=ActualActivatedSource;owner.RequireAdmission();
  return factsIngress??=new(actors,requests,ingressIndicators??=new EsDailyIndicatorReceiptReader(databases.ActorEventSourceDb),clock,sessions:sources);
 }
 public EsDailyBoundedExitFrameCursor CreateBoundedActualOriginals()
 {_=ActualActivatedSource;owner.RequireAdmission();if(cursorIssued)throw new InvalidOperationException("NATIVE.JOURNAL.ONE_BOUNDED_ORIGINAL_CURSOR");cursorIssued=true;return new(new EsDailyBoundedOriginalJournalReader(databases,scope.ReadLimits),scope.Session,scope.JournalEpoch);}
 public EsDailyBoundedExitFrameCursor CreateTimedBoundedActualOriginals(ReplayStageTimings timings)
 {_=ActualActivatedSource;owner.RequireAdmission();if(cursorIssued)throw new InvalidOperationException("NATIVE.JOURNAL.ONE_BOUNDED_ORIGINAL_CURSOR");cursorIssued=true;return new(new NativeJournalTimedOriginalReader(new EsDailyBoundedOriginalJournalReader(databases,scope.ReadLimits),timings),scope.Session,scope.JournalEpoch);}
 public ValueTask DisposeWithinOriginalCleanupAsync(AttemptSupervisor original,CancellationToken token)
 {if(!ReferenceEquals(owner,original)||owner.Snapshot().Phase!="Cleanup")throw new InvalidDataException("NATIVE.JOURNAL.ORIGINAL_CLEANUP_SCOPE_REQUIRED");retired=true;return new(cleanup??=DisposeCoreAsync(token));}
 async Task DisposeCoreAsync(CancellationToken ct){
  if(startup is{} work)try{await work.WaitAsync(ct).ConfigureAwait(false);}catch when(work.IsCompleted){}
  if(originalStartupWork is{} original)try{await original.WaitAsync(ct).ConfigureAwait(false);}catch when(original.IsCompleted){}
  if(actorsEntered){await actors.ShutdownAsync(ct).ConfigureAwait(false);actorLifetime.TrySetResult();}ingressIndicators?.Dispose();}
 public ValueTask DisposeAsync(){retired=true;return new(cleanup??=owner.RunCleanupAsync(async ct=>{
  if(startup is{} work)try{await work.WaitAsync(ct).ConfigureAwait(false);}catch when(work.IsCompleted){}
  if(originalStartupWork is{} original)try{await original.WaitAsync(ct).ConfigureAwait(false);}catch when(original.IsCompleted){}
  if(actorsEntered){await actors.ShutdownAsync(ct).ConfigureAwait(false);actorLifetime.TrySetResult();}ingressIndicators?.Dispose();return true;}));}
}








