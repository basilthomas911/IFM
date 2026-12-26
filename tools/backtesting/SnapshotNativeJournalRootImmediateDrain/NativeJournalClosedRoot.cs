using Ifm.SnapshotNativeJournalProducer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeJournalRoot;
/// <summary>No broker/provider escape. Genuine native process/resource/Apply proof remains the
/// external owned recipe's responsibility. This facade grants no financial capability.</summary>
public sealed class NativeJournalClosedRoot:IAsyncDisposable
{
 readonly ServiceProvider provider;readonly Container injector;readonly NativeJournalSourceActorOwner source;
 readonly IActorSupervisor actors;readonly NativeJournalSourceScope scope;readonly ReplayTimeProvider clock;
 readonly AttemptSupervisor owner;readonly NativeJournalActorRegistry registry;Task? cleanup;bool retired;
 internal NativeJournalClosedRoot(ServiceProvider provider,Container injector,NativeJournalSourceActorOwner source,
  IActorSupervisor actors,NativeJournalSourceScope scope,ReplayTimeProvider clock,AttemptSupervisor owner,NativeJournalActorRegistry registry)
 {this.provider=provider;this.injector=injector;this.source=source;this.actors=actors;this.scope=scope;this.clock=clock;this.owner=owner;this.registry=registry;}
 public Task<NativeJournalSourceActivation> InitializeActualSourceAsync(FuturesContractV3ReadModel actualNativeDefinition,CancellationToken token)
 {ObjectDisposedException.ThrowIf(retired,this);return source.InitializeAsync(actualNativeDefinition,token);}
 public Exception? OriginalSourceFailure=>source.OriginalSourceFailure;
 public EsDailySessionDefinition ActualActivatedSource=>source.ActualActivatedSource;
 public Task<EsDailySessionDefinition> ReadActualCommittedSourceAsync(CancellationToken token)=>source.ReadActualCommittedSourceAsync(token);
 public TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeSessionIngress CreateActualFactsOnlyIngress()=>source.CreateActualFactsOnlyIngress();
 public EsDailyBoundedExitFrameCursor CreateBoundedActualOriginals()=>source.CreateBoundedActualOriginals();
 public NativeJournalOriginalCommandProducer CreateOriginalCommandProducer(IMarketDataApi actualNativeReadonlyApi,IEsDailyOrderedSourceConsumer actualApplyJournal,int maximumCommands)
 {
  ObjectDisposedException.ThrowIf(retired,this);owner.RequireAdmission();_=source.ActualActivatedSource;registry.RequireExact(actors);
  var context=new FuturesItiSignalRealtimeContext(actors,actualNativeReadonlyApi,provider.GetRequiredService<LivePipelineEvidence>(),provider.GetRequiredService<FuturesItiSignalRuntimeTelemetry>(),provider.GetRequiredService<ILogger<FuturesItiSignalRealtimeActor>>(),esDailySourceConsumer:actualApplyJournal,businessClock:clock);
  return new(context,actualApplyJournal,clock,scope.Session.Contract,scope.Session.Date,scope.NativeEpoch,maximumCommands);
 }
 public NativeJournalActorRegistry ActualSourceRegistry=>registry;
 public ValueTask DisposeWithinOriginalCleanupAsync(AttemptSupervisor original,CancellationToken token)
 {if(!ReferenceEquals(owner,original)||owner.Snapshot().Phase!="Cleanup")throw new InvalidDataException("NATIVE.JOURNAL.ORIGINAL_CLEANUP_SCOPE_REQUIRED");retired=true;return new(cleanup??=DisposeBorrowedCoreAsync(token));}
 async Task DisposeBorrowedCoreAsync(CancellationToken token){await source.DisposeWithinOriginalCleanupAsync(owner,token);await provider.DisposeAsync().AsTask().WaitAsync(token);await injector.DisposeAsync().AsTask().WaitAsync(token);}
 readonly ReplayStageTimings originalReadTimings=new();public ReplayStageTimingSnapshot OriginalReadTimings=>originalReadTimings.Snapshot();
 public EsDailyBoundedExitFrameCursor CreateTimedBoundedActualOriginals(){originalReadTimings.Enable();return source.CreateTimedBoundedActualOriginals(originalReadTimings);}
 public ValueTask DisposeAsync(){retired=true;return new(cleanup??=owner.RunCleanupAsync(async ct=>{
  await source.DisposeAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);await provider.DisposeAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);await injector.DisposeAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);return true;}));}
}

