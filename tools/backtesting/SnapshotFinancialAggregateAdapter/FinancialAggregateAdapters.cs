using System.Collections.Immutable;
using Ifm.InMemoryCSharp;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialRuntimeAdapter;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialAggregateAdapter;
/// <summary>Actual owners only; no callback can supply a Ready, fill, exit, flat state or expected financial row.</summary>
public sealed class FinancialAggregateAdapters(FinancialPretradeChildContext context,SnapshotRuntimeProfileBinding profile,FinancialProtectionNativeRecipe nativeRecipe,EsDailyClockMapping mapping,CaseOwnedResourceObservationScope initialScope,Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>>? preparedWave):IFinancialOwnedRuntimeAdapters
{
 public FinancialAggregateAdapters(FinancialPretradeChildContext context,SnapshotRuntimeProfileBinding profile,FinancialProtectionNativeRecipe nativeRecipe,EsDailyClockMapping mapping,CaseOwnedResourceObservationScope initialScope):this(context,profile,nativeRecipe,mapping,initialScope,null){}
 FinancialAggregateStartedOwners? started;FinancialCutReconciliation? reconciled;FinancialSealedSourceCut? sealedCut;readonly List<FinancialPhysicalLease> retained=[];
 public FinancialOwnedSubject Subject=>context.Envelope.Subject;
 public void RequireFactoryBindings(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,IFinancialOwnedWorkerControl control){if(envelope!=context.Envelope||binding.ManifestSha256!=profile.ManifestSha256||!ReferenceEquals(owner,context.Owner)||!ReferenceEquals(control,context.Control))throw new InvalidDataException("FINANCIAL.AGGREGATE.FACTORY_ORIGINAL_BINDINGS_REQUIRED");}
 public CaseOwnedResourceObservationScope ObserveOwnedResources(){var scope=initialScope;if(scope.RunId!=Subject.RunId||scope.Generation!=Subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.AGGREGATE.RESOURCE_SCOPE");var process=context.Native.NativeProcessIdentity;return process is null?scope:scope with{Processes=scope.Processes.Concat(new[]{new CaseOwnedProcessIdentity(process.ProcessId,process.StartedUtcTicks,process.ExecutablePath,nativeRecipe.NativeExecutable.Sha256,true)}).ToArray()};}
 public async Task<FinancialPreparedOwners> PrepareActualOwnersAsync(CancellationToken token){if(started is not null)throw new InvalidOperationException("FINANCIAL.AGGREGATE.ONE_PREPARATION");started=await context.Bootstrap.PrepareAsync(token);return started.Receipts;}
 public async Task<WorkerPinnedFile> QualifyActualPreparedOwnersAsync(FinancialPreparedOwners prepared,CancellationToken token)
 {var s=started??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_STARTUP_REQUIRED");if(prepared!=s.Receipts||prepared.Subject!=Subject||!WorkerV2Files.AuthenticateProcess(prepared.NativeProcess)||context.Control.BusinessAdmissionEstablished)throw new InvalidDataException("FINANCIAL.AGGREGATE.ORIGINAL_UNUSED_PREPARED_OWNERS_REQUIRED");var observed=await context.InspectAsync(token);var x=new FinancialQualifiedInspection(observed.Subject,observed.OriginalClockNs,observed.GrantId,observed.FinancialRevision,observed.Orders,observed.Fills,observed.OpenPositions,observed.PendingOrders,observed.UnconfirmedWrites,observed.UnsettledCallbacks,observed.AccountComplete,observed.TrialBalanceBalanced,observed.Cash,observed.Evidence);FinancialRuntimeQualification.RequireInspection(x,Subject);WorkerPinnedFile Write(string name,object value){var path=WorkerV2Files.Within(context.Envelope.Worker.MutableDirectory,Path.Combine(context.Envelope.Worker.MutableDirectory,name));WorkerV2Files.WriteImmutable(path,value);var b=WorkerV2Files.Read(path,4194304);return new(path,b.Length,WorkerV2Files.Hash(b));}var inspection=Write("actual-run-qualification-inspection.json",x);var e=context.Envelope;var result=Write("actual-run-qualification.json",new FinancialRuntimeQualificationReceipt(2,"FinancialRuntimeQualificationReceipt.v2",Subject,e.AdapterPackage,e.Worker.ProfileManifest,e.Worker.Case,e.Worker.EffectPolicy,e.Worker.Clock,prepared,inspection,e.NativeRecipe,e.ProtectionRecipe,e.ClockAndCausalTape,e.FinancialResourceRecipe,e.CompositionRecipe??throw new InvalidDataException("FINANCIAL.AGGREGATE.COMPOSITION_PIN_REQUIRED")));FinancialRuntimeQualification.Require(profile,e,result,FinancialQualificationUse.ActiveRun);return result;}
 public async Task<WorkerV2FinalCut> RunActualLifecycleAsync(IWorkerEpochProtocol control,CancellationToken token){var s=started??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_STARTUP_REQUIRED");if(!control.BusinessAdmissionEstablished||!ReferenceEquals(control,context.Control))throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_FINANCIAL_BUSINESS_ADMISSION_REQUIRED");context.Owner.EnterPhase("FinancialLifecycle");await context.Root.AttachActualNativeSourceLifetimeAsync(context.Native.ActualNative,s.Sources,nativeRecipe,token);await context.Root.RegisterActualEstablishedServiceLifetimesAsync(s.Sources,token);if(context.InMemoryPreparedReplay)return await RunPreparedWaveAsync(s,token);var plan=FinancialSnapshotActionPlan.ReadPrepared(context.Envelope,nativeRecipe,s.Receipts,profile);var materializer=new FinancialActualActionMaterializer(context.Envelope,profile,s.Templates.Descriptor,s.Sources,context.Clock,context.Owner,context.Control);var producer=new FinancialNativeCaseEntryProducer(context.Envelope,plan,context.Root,context.Clock,context.Work,s.Sources,context.Owner,mapping,"ES.MBP10",materializer);s.Prefix.BindAfterGenuineBusinessAdmission(context.Control,producer);var preparedLastRaw=s.Sources.ObservedEpoch.LastAcknowledged?.OriginalRawOrdinal??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_PREPARED_PREFIX_REQUIRED");foreach(var input in context.Native.Prepared.OriginalInputs.Where(x=>x.SourceOrdinal>checked((long)preparedLastRaw)).ToArray()){var acknowledgement=await s.Driver.ProcessOriginalAsync(input,token);context.Bootstrap.ReportCompletedSource(s.Sources,s.Driver,acknowledgement);await producer.ExecuteExplicitActionsAfterAcknowledgementAsync(token);var cut=producer.ReadActualAcknowledgedCut()??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_CUT_REQUIRED");context.Control.ObserveQuiescentBoundary(cut);}return producer.ReadActualAcknowledgedCut()??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_FINAL_CUT_REQUIRED");}
 async Task<WorkerV2FinalCut> RunPreparedWaveAsync(FinancialAggregateStartedOwners s,CancellationToken token)
 {
  var capture=context.Root.ReadInMemoryCaptureScope();var originalScope=s.Sources.SourceBinding;
  var preparedLastRaw=s.Sources.ObservedEpoch.LastAcknowledged?.OriginalRawOrdinal??throw new InvalidOperationException("FINANCIAL.MEMORY.ACTUAL_PREPARED_PREFIX_REQUIRED");
  var schedule=(preparedWave??throw new InvalidOperationException("FINANCIAL.MEMORY.PREPARED_SCHEDULE_FACTORY_REQUIRED"))(new(capture.RunId,capture.Namespace,capture.EvaluationScopeId,capture.Contract,capture.Session,originalScope.NativeTradeEpoch,checked((long)preparedLastRaw)));
  if(schedule.Any(item=>item.OriginalRawOrdinal<=checked((long)preparedLastRaw)))throw new InvalidDataException("FINANCIAL.MEMORY.SCHEDULE_TRIGGER_ALREADY_IN_PREPARED_PREFIX");
  var producer=new FinancialPreparedWaveEntryProducer(context.Envelope,context.Root,context.Clock,context.Work,s.Sources,context.Owner,mapping,schedule);
  s.Prefix.BindAfterGenuineBusinessAdmission(context.Control,producer);
  foreach(var input in context.Native.Prepared.OriginalInputs.Where(x=>x.SourceOrdinal>checked((long)preparedLastRaw)).ToArray())
  {
   var ack=await s.Driver.ProcessOriginalAsync(input,token);context.Bootstrap.ReportCompletedSource(s.Sources,s.Driver,ack);
   await producer.ExecutePreparedActionsAfterAcknowledgementAsync(token);context.Control.ObserveQuiescentBoundary(producer.ReadActualAcknowledgedCut());
  }
  return producer.ReadActualAcknowledgedCut();
 }
 public async Task<FinancialSealedSourceCut> SealEntryProducerAndReadActualCutAsync(CancellationToken token)=>sealedCut=await (started??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_STARTUP_REQUIRED")).Driver.SealEntryProducerAndReadActualCutAsync(token);
 public Task RetainUnjoinedPhysicalLeaseAsync(FinancialPhysicalLease lease,CancellationToken token){token.ThrowIfCancellationRequested();retained.Add(lease);return RetainUnresolvedOriginalsAsync("Original physical lease remains unjoined",token);}
 public async Task SealNewEntriesAsync(WorkerV2FinalCut cut,CancellationToken token){var actual=await SealEntryProducerAndReadActualCutAsync(token);if(actual.Cut is null||!FinancialNativeDrainRules.SameCut(actual.Cut,cut))throw new InvalidDataException("FINANCIAL.AGGREGATE.ORIGINAL_ENTRY_CUT_REQUIRED");}
 public async Task<FinancialCutReconciliation> DrainExistingFinancialOwnersAsync(WorkerV2FinalCut cut,CancellationToken token){var s=started??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_STARTUP_REQUIRED");if(sealedCut?.Cut is null||!FinancialNativeDrainRules.SameCut(sealedCut.Cut,cut))throw new InvalidOperationException("FINANCIAL.AGGREGATE.SEALED_ENTRY_REQUIRED");var result=await s.Driver.ObserveFinalFinancialStateAsync(new ActualFinancialFinalObservation(Subject,context.Root,context.Clock,context.Work,context.Owner,s.Sources),token);return reconciled=result.ActualReconciliation;}
 public async Task StopNativeAndClockAfterReconciliationAsync(CancellationToken token){var s=started??throw new InvalidOperationException();var r=reconciled??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_RECONCILIATION_REQUIRED");var b=r.ActualDrainBoundary??throw new InvalidOperationException();await s.Driver.StopNativeAfterReconciliationAsync(r,b,token);await context.Native.StopAfterActualReconciliationAsync(s.Driver,r,b,token);await context.Bootstrap.ReleaseActualPreparedInputsAsync();await context.Clock.DisposeAsync();}
 public Task RetainUnresolvedOriginalsAsync(string reason,CancellationToken token){token.ThrowIfCancellationRequested();var path=Path.Combine(context.Envelope.Worker.MutableDirectory,"aggregate-unresolved-originals.json");if(!File.Exists(path))WorkerV2Files.WriteImmutable(path,new{Subject,Reason=reason,ActualNative=context.Native.NativeProcessIdentity,RetainedPhysicalLeases=retained.Count,FinancialReadiness=false});return Task.CompletedTask;}
}
public sealed class FinancialAggregateFactory:IFinancialOwnedCompositionFactory
{
 readonly FinancialPretradeChildInput input;readonly IFinancialWorkerLifetimeBoundary lifetime;readonly Action<AttemptSupervisor,Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedProgress;readonly Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>>? preparedWave;
 FinancialDeferredAggregate? created;
 public FinancialAggregateFactory(FinancialPretradeChildInput input,IFinancialWorkerLifetimeBoundary lifetime):this(input,lifetime,null){}
 public FinancialAggregateFactory(FinancialPretradeChildInput input,IFinancialWorkerLifetimeBoundary lifetime,Action<AttemptSupervisor,Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedProgress){this.input=input;this.lifetime=lifetime;this.preparedProgress=preparedProgress;}
 public FinancialAggregateFactory(FinancialPretradeChildInput input,IFinancialWorkerLifetimeBoundary lifetime,Action<AttemptSupervisor,Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedProgress,Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>> preparedWave):this(input,lifetime,preparedProgress){this.preparedWave=preparedWave;}
 public IFinancialWorkerLifetimeBoundary LifetimeBoundary=>lifetime;
 public IFinancialOwnedRuntimeAdapters Create(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,IFinancialOwnedWorkerControl control)
 {WorkerV2Files.Verify(input.Envelope);var expected=WorkerV2Files.ReadJson<FinancialOwnedInvocationEnvelope>(input.Envelope.Path,1048576);if(expected!=envelope||owner.Identity.RunId!=envelope.Subject.RunId||owner.Identity.Generation!=envelope.Subject.ControlGeneration||control is not FinancialOwnedWorkerControl concrete||control.RunId!=envelope.Subject.RunId||control.Generation!=envelope.Subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.AGGREGATE.ORIGINAL_FACTORY_BINDING_REQUIRED");var original=new FinancialDeferredAggregate(input,envelope,profile,owner,concrete,preparedProgress,preparedWave);if(Interlocked.CompareExchange(ref created,original,null) is not null)throw new InvalidOperationException("FINANCIAL.AGGREGATE.ONE_ORIGINAL_CREATED_ADAPTER_REQUIRED");return original;}
 public Task<bool> TryCleanupOriginalUnadmittedAsync(FinancialOwnedSubject expected)
  =>Volatile.Read(ref created) is{} original?original.TryCleanupOriginalUnadmittedAsync(expected):Task.FromResult(false);
}
public sealed class FinancialDeferredAggregate:IFinancialOwnedRuntimeAdapters
{
 readonly FinancialPretradeChildInput input;readonly FinancialOwnedInvocationEnvelope envelope;readonly SnapshotRuntimeProfileBinding profile;readonly AttemptSupervisor owner;readonly FinancialOwnedWorkerControl control;readonly CaseOwnedResourceObservationScope initial;FinancialAggregateAdapters? actual;Task<FinancialPreparedOwners>? preparing;
 FinancialPretradeChildContext? originalContext;readonly SemaphoreSlim unadmittedCleanupGate=new(1,1);bool originalUnadmittedCleanupCompleted;
 readonly Action<AttemptSupervisor,Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedProgress;readonly Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>>? preparedWave;
 public FinancialOwnedSubject Subject=>envelope.Subject;
 public FinancialDeferredAggregate(FinancialPretradeChildInput i,FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p,AttemptSupervisor o,FinancialOwnedWorkerControl c):this(i,e,p,o,c,null){}
 public FinancialDeferredAggregate(FinancialPretradeChildInput i,FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p,AttemptSupervisor o,FinancialOwnedWorkerControl c,Action<AttemptSupervisor,Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedProgress){this.preparedProgress=preparedProgress;input=i;envelope=e;profile=p;owner=o;control=c;WorkerV2Files.Verify(i.Composition);var recipe=WorkerV2Files.ReadJson<FinancialCompositionRecipe>(i.Composition.Path,1048576);FinancialCompositionRecipeRules.Validate(recipe,e.Subject);WorkerV2Files.Verify(recipe.InitialObservationScope);initial=WorkerV2Files.ReadJson<CaseOwnedResourceObservationScope>(recipe.InitialObservationScope.Path,1048576);if(initial.RunId!=e.Subject.RunId||initial.Generation!=e.Subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.AGGREGATE.ORIGINAL_OBSERVATION_SCOPE_REQUIRED");}
 public FinancialDeferredAggregate(FinancialPretradeChildInput i,FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p,AttemptSupervisor o,FinancialOwnedWorkerControl c,Action<AttemptSupervisor,Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedProgress,Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>>? preparedWave):this(i,e,p,o,c,preparedProgress){this.preparedWave=preparedWave;}
 public CaseOwnedResourceObservationScope ObserveOwnedResources()=>actual?.ObserveOwnedResources()??initial;
 public Task<FinancialPreparedOwners> PrepareActualOwnersAsync(CancellationToken token){if(preparing is not null)throw new InvalidOperationException("FINANCIAL.AGGREGATE.ONE_STARTUP");return preparing=Prepare(token);}
 async Task<FinancialPreparedOwners> Prepare(CancellationToken token){owner.EnterFixturePreparationPhase();var context=await FinancialPretradeChildContext.ConstructWithOriginalOwnersAsync(input,profile,owner,control,token);originalContext=context;if(preparedProgress is{} progress)context.Bootstrap.BindPreparedSourceProgress((frame,cut,pin)=>progress(owner,frame,cut,pin));var recipe=WorkerV2Files.ReadJson<FinancialProtectionNativeRecipe>(envelope.NativeRecipe.Path,1048576);var mapping=System.Text.Json.JsonSerializer.Deserialize<EsDailyClockMapping>(WorkerV2Files.Read(envelope.Worker.Clock.Path,1048576),EsDailySnapshotJson.CreateOptions())!;actual=new(context,profile,recipe,mapping,initial,preparedWave);return await actual.PrepareActualOwnersAsync(token);}
 public async Task<bool> TryCleanupOriginalUnadmittedAsync(FinancialOwnedSubject expected)
 {
  if(originalContext is not{InMemoryPreparedReplay:true})return false;
  await unadmittedCleanupGate.WaitAsync(owner.CleanupToken).ConfigureAwait(false);
  try
  {
   return await FinancialUnadmittedCleanupGate.TryRunAsync(Subject,expected,owner.Identity,envelope.Worker.Subject.StartOperationId,envelope.Worker.Subject.SubmittedRequestSha256,control.RunId,control.Generation,
    ()=>control.BusinessAdmissionEstablished,()=>control.AdmissionClosed,preparing,async()=>
    {
     if(originalUnadmittedCleanupCompleted)return;
     var context=originalContext??throw new InvalidOperationException("FINANCIAL.UNADMITTED.ORIGINAL_CONTEXT_NOT_CONSTRUCTED");
     context.RequireOriginalProtocol();
     var actualCleanup=await context.StopPartialStartupAndJoinAsync(owner.CleanupToken).ConfigureAwait(false);
     originalUnadmittedCleanupCompleted=true;
     WorkerV2Files.WriteImmutable(Path.Combine(envelope.Worker.MutableDirectory,"original-unadmitted-startup-cleanup.json"),
      new{Contract="FinancialOriginalUnadmittedCleanup.v1",Subject,ActualCleanup=actualCleanup,FailedAttemptPreserved=true,
       StrategyReplayed=false,BusinessAdmissionEstablished=false,FinancialReconciliationClaimed=false});
    }).ConfigureAwait(false);
  }
  finally{unadmittedCleanupGate.Release();}
 }
 FinancialAggregateAdapters Actual=>actual??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ACTUAL_OWNER_NOT_YET_CONSTRUCTED");
 public Task<WorkerPinnedFile> QualifyActualPreparedOwnersAsync(FinancialPreparedOwners p,CancellationToken t)=>Actual.QualifyActualPreparedOwnersAsync(p,t);
 public Task<WorkerV2FinalCut> RunActualLifecycleAsync(IWorkerEpochProtocol c,CancellationToken t)=>Actual.RunActualLifecycleAsync(c,t);
 public Task<FinancialSealedSourceCut> SealEntryProducerAndReadActualCutAsync(CancellationToken t)=>Actual.SealEntryProducerAndReadActualCutAsync(t);
 public Task RetainUnjoinedPhysicalLeaseAsync(FinancialPhysicalLease l,CancellationToken t)=>Actual.RetainUnjoinedPhysicalLeaseAsync(l,t);
 public Task SealNewEntriesAsync(WorkerV2FinalCut c,CancellationToken t)=>Actual.SealNewEntriesAsync(c,t);
 public Task<FinancialCutReconciliation> DrainExistingFinancialOwnersAsync(WorkerV2FinalCut c,CancellationToken t)=>Actual.DrainExistingFinancialOwnersAsync(c,t);
 public Task StopNativeAndClockAfterReconciliationAsync(CancellationToken t)=>Actual.StopNativeAndClockAfterReconciliationAsync(t);
 public Task RetainUnresolvedOriginalsAsync(string reason,CancellationToken token){if(actual is not null)return actual.RetainUnresolvedOriginalsAsync(reason,token);token.ThrowIfCancellationRequested();var path=Path.Combine(envelope.Worker.MutableDirectory,"aggregate-before-startup-retained.json");if(!File.Exists(path))WorkerV2Files.WriteImmutable(path,new{Subject,Reason=reason,StartupAttempted=preparing is not null,OriginalOwner=owner.Identity,FinancialReadiness=false});return Task.CompletedTask;}
}

/// <summary>Completed original preparation only: never wait on the preparation task from inside itself.</summary>
public static class FinancialUnadmittedCleanupGate
{
 public static async Task<bool> TryRunAsync(FinancialOwnedSubject actual,FinancialOwnedSubject expected,AttemptBudgetIdentity originalBudget,
  Guid expectedStartOperation,string expectedRequestSha256,Guid controlRun,long controlGeneration,Func<bool> businessAdmissionEstablished,Func<bool> admissionClosed,Task? originalPreparation,Func<Task> originalCleanup)
 {
  if(actual!=expected||originalBudget.RunId!=actual.RunId||originalBudget.Generation!=actual.ControlGeneration||originalBudget.StartOperationId!=expectedStartOperation||originalBudget.SubmittedRequestSha256!=expectedRequestSha256||controlRun!=actual.RunId||controlGeneration!=actual.ControlGeneration)
   throw new InvalidDataException("FINANCIAL.UNADMITTED.ORIGINAL_IDENTITY_REQUIRED");
  ArgumentNullException.ThrowIfNull(businessAdmissionEstablished);ArgumentNullException.ThrowIfNull(admissionClosed);ArgumentNullException.ThrowIfNull(originalCleanup);
  if(originalPreparation is not{IsCompleted:true}||businessAdmissionEstablished()||!admissionClosed())return false;
  await originalCleanup().ConfigureAwait(false);return true;
 }
}

