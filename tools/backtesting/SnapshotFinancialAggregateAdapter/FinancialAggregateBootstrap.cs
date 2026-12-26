using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialNativeSession;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialNativePublication;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotFinancialAggregateAdapter;
public sealed record FinancialPreparedConfigurationStartup(WorkerPinnedFile ReadOnlySources,WorkerPinnedFile DeploymentBody,WorkerPinnedFile DeploymentCommand,WorkerPinnedFile FundingRecipe,int MaximumWaitSeconds)
{[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public FinancialPreparedExitAtrSeed? SelectedExitAtrSeed{get;init;}};
public sealed record FinancialAggregateStartupInput(FinancialDefinitionImport Definitions,ActivateEsDailySessionCommand SourceActivation,NativeJournalBinding SourceBinding,EsDailyJournalReadLimits JournalLimits,WorkerPinnedFile Calibration,string AllowedInputRoot,string RawSourceSha256,int MaximumCalibrationBytes,int MaximumCalibrationRows,NormalPreparedHistorySetupInput PreparedHistory,FinancialCaseExecutionIntent ExecutionIntent,DateTime OpenUtc,DateTime FlattenUtc,long PrefixLastRawOrdinal,int MaximumActorConcurrency,FinancialNativePublicationLimits PublicationLimits)
{public FinancialPreparedConfigurationStartup? PreparedConfiguration{get;init;}public bool InMemoryPreparedReplay{get;init;}[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public WorkerPinnedFile? PreparedMarketPublications{get;init;}};
public sealed record FinancialAggregateStartedOwners(FinancialPreparedOwners Receipts,FinancialNativeSourceOwners Sources,FinancialNativeFrameDriver Driver,FinancialNativeFramePublicationSink Publications,FinancialPrefixEntryOwner Prefix,FinancialPreparedTemplateFiles Templates);
public sealed class FinancialAggregateBootstrap
{
 readonly FinancialOwnedInvocationEnvelope e;readonly SnapshotRuntimeProfileBinding profile;readonly AttemptSupervisor owner;readonly SnapshotFinancialClock clock;readonly FinancialCausalWorkRegistry work;readonly FinancialOwnedWorkerControl control;readonly FinancialRootFacade root;readonly FinancialNativeSessionOwner native;readonly FinancialProtectionNativeRecipe recipe;readonly FinancialAggregateStartupInput input;Ifm.SnapshotFinancialSourceContractApi.FinancialSourceContractApi? contractApi;bool entered;
 FinancialNativeSourceOwners? heldSources;FinancialNativeFramePublicationSink? heldPublication;FinancialNativeFrameDriver? heldDriver;
 Action<Guid,WorkerV2FinalCut,WorkerPinnedFile>? preparedSourceProgress;
 readonly FinancialSourceProgressCadence memoryProgressCadence=new();
 public void BindPreparedSourceProgress(Action<Guid,WorkerV2FinalCut,WorkerPinnedFile> observer)
 {ArgumentNullException.ThrowIfNull(observer);if(entered||preparedSourceProgress is not null)throw new InvalidOperationException("FINANCIAL.AGGREGATE.ONE_ORIGINAL_PROGRESS_OBSERVER_REQUIRED");preparedSourceProgress=observer;}
 public FinancialCausalBarrier.Work? RetainedSetupFrame{get;private set;}
 public FinancialRootFrameLease? RetainedSetupLease{get;private set;}
 public void MarkActualSetupCleanupCompleted(FinancialCausalBarrier.Work frame){if(!ReferenceEquals(frame,RetainedSetupFrame)||RetainedSetupLease is{JoinedAndReleased:false})throw new InvalidOperationException("FINANCIAL.AGGREGATE.ORIGINAL_SETUP_CLEANUP_NOT_JOINED");RetainedSetupLease=null;RetainedSetupFrame=null;}
 public bool TryReadOriginalFailedSourceCleanupFrame(out FinancialCausalBarrier.Work? frame,out FinancialRootFrameLease? lease)
 {
  frame=heldDriver?.RetainedFailedFrame;lease=null;if(frame is null)return false;
  if(control.BusinessAdmissionEstablished||RetainedSetupFrame is not null)throw new InvalidOperationException("FINANCIAL.AGGREGATE.UNADMITTED_FAILED_SOURCE_CLEANUP_ONLY");
  var publication=heldPublication??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ORIGINAL_FAILED_PUBLICATION_REQUIRED");
  lease=publication.RetainedFailedFrameLease??throw new InvalidOperationException("FINANCIAL.AGGREGATE.ORIGINAL_FAILED_SOURCE_LEASE_REQUIRED");
  FinancialRetainedNativeCleanupRules.Require(frame,publication.FailedFrame?.ActualFrameId,lease.ActualFrameId,lease.JoinedAndReleased);
  return true;
 }
 public void MarkActualFailedSourceCleanupCompleted(FinancialCausalBarrier.Work frame,FinancialRootFrameLease lease)
 {
  if(control.BusinessAdmissionEstablished||!ReferenceEquals(frame,heldDriver?.RetainedFailedFrame))throw new InvalidOperationException("FINANCIAL.AGGREGATE.ORIGINAL_FAILED_SOURCE_REQUIRED");
  heldPublication!.MarkOriginalFailedFrameCleanupCompleted(frame,lease);heldDriver!.MarkOriginalFailedFrameCleanupCompleted(frame);
 }
 public FinancialAggregateBootstrap(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p,AttemptSupervisor o,SnapshotFinancialClock c,FinancialCausalWorkRegistry w,FinancialOwnedWorkerControl control,FinancialRootFacade root,FinancialNativeSessionOwner native,FinancialProtectionNativeRecipe recipe,FinancialAggregateStartupInput input){if(e.Subject!=recipe.Subject||input.SourceBinding.RunId!=e.Subject.RunId||input.PrefixLastRawOrdinal<1||input.PrefixLastRawOrdinal>=recipe.MaximumRawFrames)throw new InvalidDataException("FINANCIAL.AGGREGATE.EXACT_STARTUP_INPUT_REQUIRED");w.RequireOriginalOwner(c,o);this.e=e;profile=p;owner=o;clock=c;work=w;this.control=control;this.root=root;this.native=native;this.recipe=recipe;this.input=input;}
 internal void ReportCompletedSource(FinancialNativeSourceOwners sources,FinancialNativeFrameDriver driver,NativeAcknowledgedJournalFrame acknowledgement)
 {
  if(!entered||!ReferenceEquals(sources,heldSources))throw new InvalidDataException("FINANCIAL.AGGREGATE.ORIGINAL_PROGRESS_SOURCE_REQUIRED");
  var phase=owner.Snapshot().Phase;
  if(phase!=AttemptSupervisor.FixturePreparationPhase&&phase!="FinancialLifecycle")throw new InvalidDataException("FINANCIAL.AGGREGATE.ACTUAL_SOURCE_PROGRESS_PHASE_REQUIRED");
  var completed=work.ReadQuiescentFrameSequence();var frame=driver.LastCompletedSourceFrameId;
  if(!ReferenceEquals(sources.ObservedEpoch.LastAcknowledged!,acknowledgement)||sources.ObservedEpoch.HasUnconfirmedFrame)throw new InvalidDataException("FINANCIAL.AGGREGATE.ACTUAL_COMPLETED_PREFIX_REQUIRED");
  var cut=new WorkerV2FinalCut(clock.GetUtcNow(),completed,"ES.MBP10",checked((long)acknowledgement.OriginalRawOrdinal),acknowledgement.ActualApplySequence,phase==AttemptSupervisor.FixturePreparationPhase?"PreparedNativeInput":"ActualFinancialSourceBoundary",[new("ES.MBP10",checked((long)acknowledgement.OriginalRawOrdinal))]);
  if(input.InMemoryPreparedReplay)
  {
   owner.ObserveProgress("PreparedNativeInputAcknowledged",completed);
   if(preparedSourceProgress is null)return;
   var boundary=acknowledgement.OriginalRawOrdinal==(ulong)input.PrefixLastRawOrdinal||acknowledgement.OriginalRawOrdinal==(ulong)recipe.MaximumRawFrames;
   if(!memoryProgressCadence.Select(owner.PhysicalTime.GetTimestamp(),owner.PhysicalTime.TimestampFrequency,boundary))return;
   var receipt=heldPublication?.LastCompletedMemoryReceipt;
   if(receipt is null||receipt.ActualFrameId!=frame||receipt.OriginalRawOrdinal!=(long)acknowledgement.OriginalRawOrdinal||receipt.ActualApplySequence!=acknowledgement.ActualApplySequence||!receipt.InputAcknowledgementObserved||!receipt.OriginalFrameLeaseReleased)
    throw new InvalidDataException("FINANCIAL.MEMORY.ACTUAL_COMPLETED_SOURCE_PROGRESS_RECEIPT_REQUIRED");
   WorkerV2Files.WriteImmutable(Path.Combine(e.Worker.MutableDirectory,"aggregate-publications","actual-completed-source-frame-"+frame.ToString("N")+".json"),new{Version=3,ActualFrameId=receipt.ActualFrameId,OriginalRawOrdinal=receipt.OriginalRawOrdinal,ActualNativeAcknowledgement=acknowledgement,SourceFrameIdDeclared=acknowledgement.ActualSourceReplayFrameId.HasValue,ActualJournalSourceCommands=receipt.ActualJournalSourceCommands,InputAcknowledgementObserved=receipt.InputAcknowledgementObserved,OriginalFrameLeaseReleased=receipt.OriginalFrameLeaseReleased,FinancialReadinessInferred=false});
  }
  var path=Path.Combine(e.Worker.MutableDirectory,"aggregate-publications","actual-completed-source-frame-"+frame.ToString("N")+".json");var bytes=WorkerV2Files.Read(path,8388608);var proof=new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes));
  if(preparedSourceProgress is{} progress)progress(frame,cut,proof);else owner.ObserveProgress("PreparedNativeInputAcknowledged",completed);
 }
 public async Task<FinancialAggregateStartedOwners> PrepareAsync(CancellationToken token)
 {
  if(entered||control.BusinessAdmissionEstablished)throw new InvalidOperationException("FINANCIAL.AGGREGATE.ONE_NONEXECUTING_STARTUP_REQUIRED");entered=true;
  var actual=await native.PrepareActualNativeAsync(token);contractApi=new(actual.ActualNativeDefinition,clock);FinancialNativeSourceOwners? source=null;
  await Frame(async()=>{await root.InitializeActualOwnedSchemasAsync(token);await root.StartFinancialActorFamilyAsync(input.MaximumActorConcurrency,token);await root.ImportActualDefinitionsAsync(input.Definitions,native.ActualNative,token);await root.ActivateActualFactsOnlySourceAsync(input.SourceActivation,actual.ActualNativeDefinition,input.SourceBinding,token);source=heldSources=await root.CreateActualNativeSourceOwnersAsync(native.ActualNative,input.SourceBinding,input.JournalLimits,input.Calibration,input.AllowedInputRoot,input.RawSourceSha256,input.MaximumCalibrationBytes,input.MaximumCalibrationRows,token);await root.StartBrokerObservationOwnersAsync(token);await root.StartSnapshotAuditAsync(token);},token);
  var sources=source!;var prefix=new FinancialPrefixEntryOwner(e,sources,clock,work,owner);
  var publication=heldPublication=await FinancialNativeFramePublicationSink.CreateAsync(root,sources,native.ActualNative,clock,work,owner,contractApi.Api,actual.ActualNativeDefinition,e.Worker.MutableDirectory,Path.Combine(e.Worker.MutableDirectory,"aggregate-publications"),input.PublicationLimits,token);
  if(input.InMemoryPreparedReplay)publication.UseBoundedMemoryReceipts();
  var driver=heldDriver=new FinancialNativeFrameDriver(clock,work,sources,native.ActualNative,owner,new Physical(root,sources),publication,prefix,new("ES.MBP10",recipe.MaximumRawFrames,1312));
  foreach(var row in actual.OriginalInputs.Where(x=>x.SourceOrdinal<=input.PrefixLastRawOrdinal))
  {
   var acknowledgement=await driver.ProcessOriginalAsync(row,token);ReportCompletedSource(sources,driver,acknowledgement);
  }
  if(sources.ObservedEpoch.LastAcknowledged?.OriginalRawOrdinal!=(ulong)input.PrefixLastRawOrdinal)throw new InvalidDataException("FINANCIAL.AGGREGATE.ACTUAL_PREFIX_MISSING");
  FinancialPreparedTemplateFiles? templates=null;string? protectionType=null;
  await Frame(async()=>{if(input.InMemoryPreparedReplay)await root.DeclareInMemoryPreparedBindingEndAsync(actual.OriginalInputs.Last().AvailabilityNs,token);var prepared=await PrepareConfigurationAsync(sources,token);protectionType=prepared.ProtectionType;var projection=prepared.Projection;if(input.InMemoryPreparedReplay)await root.PrepareInMemoryFinancialInputsAsync(token);templates=await FinancialCaseMaterializer.WritePreparedAsync(e,recipe,profile,projection,sources,clock,owner,control,input.PrefixLastRawOrdinal,token);var timer=await root.ExerciseActualPretradeMonitorClockAsync(checked(input.PrefixLastRawOrdinal+1),token);WorkerV2Files.WriteImmutable(Path.Combine(e.Worker.MutableDirectory,"aggregate-actual-monitor-clock.json"),timer);},token);
  WorkerPinnedFile Write(string name,object value){var path=Path.Combine(e.Worker.MutableDirectory,name);WorkerV2Files.WriteImmutable(path,value);var b=WorkerV2Files.Read(path,33554432);return new(path,b.Length,WorkerV2Files.Hash(b));}
  var readiness=Write("aggregate-native-observed.json",new{Process=actual.ActualProcess,Epoch=recipe.NativeTradeEpoch,actual.InitializationAcknowledgment,Prefix=sources.ObservedEpoch.LastAcknowledged!});var clockPin=Write("aggregate-clock-observed.json",new{clock.RunId,clock.Generation,OriginalNs=clock.GetTimestamp(),QuiescentFrame=work.ReadQuiescentFrameSequence()});var protectionPin=Write("aggregate-protection-observed.json",new{OwnerType=protectionType,Binding=sources.SourceBinding,ActualPrefix=sources.ObservedEpoch.LastAcknowledged!});var scope=Write("aggregate-financial-observed.json",new{Subject=e.Subject,ActualRoot=root.Inspect(),EntriesPermitted=false});
  return new(new(e.Subject,actual.ActualProcess,recipe.NativeTradeEpoch,readiness,clockPin,protectionPin,scope){PreparedTemplateInputs=templates!.Descriptor},sources,driver,publication,prefix,templates!);
 }
 async Task<(EsDailyAuthorizedSnapshotProjection Projection,string? ProtectionType)> PrepareConfigurationAsync(FinancialNativeSourceOwners sources,CancellationToken token)
 {
  if(input.PreparedConfiguration is{} prepared)
  {
   if(prepared.MaximumWaitSeconds is <1 or >30)throw new InvalidDataException("FINANCIAL.AGGREGATE.PREPARED_WAIT_BOUND");
   WorkerV2Files.Verify(prepared.DeploymentCommand);WorkerV2Files.Verify(prepared.FundingRecipe);
   var command=WorkerV2Files.ReadJson<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.BeginEsDailyDeploymentCommand>(prepared.DeploymentCommand.Path,4194304);
   var bytes=WorkerV2Files.Read(prepared.FundingRecipe.Path,4194304);
   var recipe=System.Text.Json.JsonSerializer.Deserialize<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCandidateFundingRecipe>(bytes,TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.AGGREGATE.FUNDING_REQUIRED");
   var transport=profile.Manifest.TransportLimits!;
   var funding=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyFundingRecipeContract.Bind(bytes,prepared.FundingRecipe.Sha256,recipe.PublicationReference,new(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount));
   var snapshots=FinancialMaterializedCaseRules.ReadTemplateSnapshots(e.Worker.Case);
   var bound=await root.BindPreparedFinancialCaseAsync(command,input.ExecutionIntent,sources,input.OpenUtc,input.FlattenUtc,snapshots,funding,TimeSpan.FromSeconds(prepared.MaximumWaitSeconds),token).ConfigureAwait(false);
   return(bound.Configuration,bound.Owners.Protection.GetType().AssemblyQualifiedName);
  }
  await root.ImportAndPublishActualPreparedHistoryAsync(input.PreparedHistory,token).ConfigureAwait(false);
  await root.ImportActualCaseSetupAsync(token).ConfigureAwait(false);
  var assigned=await root.ReadActualCaseExecutionInputsAsync(input.ExecutionIntent,token).ConfigureAwait(false);
  root.BindExecutionPlan(assigned.DetachedPlan);
  await root.InitializePaperAndMonitorAsync(assigned.ActualAssignedBundle,input.SourceBinding.Session,input.OpenUtc,input.FlattenUtc,sources,token).ConfigureAwait(false);
  var protection=await root.RequireActualProtectionAdmissionAsync(sources,token).ConfigureAwait(false);
  var projection=await root.ExportAssignedSnapshotInputsAsync(e.Subject.Contract,input.SourceBinding.Session.Date,clock.GetTimestamp(),token).ConfigureAwait(false)??throw new InvalidDataException("FINANCIAL.AGGREGATE.ACTUAL_ASSIGNED_EXPORT_MISSING");
  return(projection,protection.GetType().AssemblyQualifiedName);
 }
 public async Task ReleaseActualPreparedInputsAsync(){if(heldPublication is{} publication){await publication.DisposeAsync();heldPublication=null;}if(heldSources is{} sources){sources.Dispose();heldSources=null;}}
 async Task Frame(Func<Task> action,CancellationToken token){var f=work.BeginFrame(checked(work.ReadQuiescentFrameSequence()+1));using(work.EnterRoot(f)){RetainedSetupFrame=f;var lease=await root.BindActualFinancialFrameAsync(token);RetainedSetupLease=lease;var joining=false;try{await action();WriteStartupFrameEvidence("BeforeJoin",f);root.RequireActualStartupTransportNotFaulted();joining=true;await lease.DrainAndReleaseAsync(token);await work.CompleteCurrentFrameAsync(token);MarkActualSetupCleanupCompleted(f);}catch(Exception primary){try{WriteStartupFrameEvidence(joining?"JoinFailure":"ActionFailure",f);}catch(Exception diagnostic){primary.Data["ActualStartupFrameDiagnosticFailure"]=diagnostic.ToString();}try{var cleanup=await root.RunActualPretradeCleanupAsync(async ct=>{using var cleanupDatabase=await root.BindActualPretradeCleanupDatabaseFrameAsync(ct);var observed=await root.StopActualUnadmittedStartupAsync(ct);await lease.DrainAndReleaseAsync(ct);await work.CompleteCurrentFrameAsync(ct);MarkActualSetupCleanupCompleted(f);return observed;},owner.CleanupToken);WorkerV2Files.WriteImmutable(Path.Combine(e.Worker.MutableDirectory,"aggregate-partial-frame-cleanup.json"),cleanup);}catch(Exception cleanup){primary.Data["ActualPartialFrameCleanupFailure"]=cleanup.ToString();}throw;}}}
 void WriteStartupFrameEvidence(string phase,FinancialCausalBarrier.Work actualFrame){var evidence=FinancialStartupFrameEvidence.Capture(phase,actualFrame,work,root.CaptureActualStartupOwnershipDiagnostics());WorkerV2Files.WriteImmutable(Path.Combine(e.Worker.MutableDirectory,"aggregate-setup-frame-"+actualFrame.FrameSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)+"-"+phase+".json"),evidence);}
 sealed class Physical(FinancialRootFacade root,FinancialNativeSourceOwners source):IFinancialNativePhysicalEffects{public ValueTask<T> RunNativeRpcAsync<T>(Func<CancellationToken,Task<T>> operation,CancellationToken token)=>root.RunActualNativeSourceOperationAsync(source,operation,token);}
}

public static class FinancialRetainedNativeCleanupRules
{
 public static void Require(FinancialCausalBarrier.Work original,Guid? failedFrameId,Guid originalLeaseFrameId,bool leaseReleased)
 {
  ArgumentNullException.ThrowIfNull(original);
  if(original.FrameId==Guid.Empty||failedFrameId!=original.FrameId||originalLeaseFrameId!=original.FrameId||leaseReleased)
   throw new InvalidDataException("FINANCIAL.AGGREGATE.EXACT_FAILED_SOURCE_WORK_AND_LEASE_REQUIRED");
 }
}


