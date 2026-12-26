using Ifm.ResearchNormalPreparation;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialNativeSession;
using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotPreparedHistoryOwner;
using Ifm.SnapshotNativeFeedOwner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialAggregateAdapter;
public sealed record FinancialPretradeChildInput(int Version,string Contract,WorkerPinnedFile Envelope,WorkerPinnedFile Composition,WorkerPinnedFile PreparationRecipe,WorkerPinnedFile NativeRequest,WorkerPinnedFile StartupInput,WorkerPinnedFile Control);
public sealed class FinancialPretradeChildContext
{
 public FinancialOwnedInvocationEnvelope Envelope{get;}public AttemptSupervisor Owner{get;}public FinancialOwnedWorkerControl Control{get;}public SnapshotFinancialClock Clock{get;}public FinancialCausalWorkRegistry Work{get;}public FinancialRootFacade Root{get;}public FinancialNativeSessionOwner Native{get;}public FinancialAggregateBootstrap Bootstrap{get;}
 public PreparedReadOnlySourceScope HeldInputs{get;}public PinnedOriginalPreparedOwner? OriginalOwner{get;}public CaseAccessSession Access{get;}public Ifm.SnapshotFinancialPostgres.FinancialEstablishedPostgres Postgres{get;}
 public FinancialPhysicalLease? Physical{get;}
 public bool InMemoryPreparedReplay{get;private init;}
 readonly FinancialOriginalProtocolBinding protocol;readonly FinancialPretradeAdmission? admission;
 Ifm.SnapshotFinancialCausality.FinancialCausalBarrier.Work? retainedFrame;FinancialRootFrameLease? retainedLease;bool retainedFailedSourceFrame;
 FinancialPretradeChildContext(FinancialOwnedInvocationEnvelope e,AttemptSupervisor o,FinancialOwnedWorkerControl c,SnapshotFinancialClock clock,FinancialCausalWorkRegistry work,FinancialRootFacade root,FinancialNativeSessionOwner native,FinancialAggregateBootstrap bootstrap,PreparedReadOnlySourceScope held,PinnedOriginalPreparedOwner? original,CaseAccessSession access,Ifm.SnapshotFinancialPostgres.FinancialEstablishedPostgres pg,FinancialOriginalProtocolBinding protocol,FinancialPretradeAdmission? admission,FinancialPhysicalLease? physical){Physical=physical;Envelope=e;Owner=o;Control=c;Clock=clock;Work=work;Root=root;Native=native;Bootstrap=bootstrap;HeldInputs=held;OriginalOwner=original;Access=access;Postgres=pg;this.protocol=protocol;this.admission=admission;}
 public static Task<FinancialPretradeChildContext> ConstructAsync(FinancialPretradeChildInput input,CancellationToken token)=>ConstructWithOriginalOwnersAsync(input,null,null,null,token);
 public static async Task<FinancialPretradeChildContext> ConstructWithOriginalOwnersAsync(FinancialPretradeChildInput input,SnapshotRuntimeProfileBinding? existingProfile,AttemptSupervisor? existingOwner,FinancialOwnedWorkerControl? existingControl,CancellationToken token)
 {
  if(input.Version!=1||input.Contract!="FinancialPretradeChild.v1")throw new InvalidDataException("FINANCIAL.CHILD.SCHEMA");
  T Read<T>(WorkerPinnedFile p){WorkerV2Files.Verify(p);return WorkerV2Files.ReadJson<T>(p.Path,33554432);}
  var e=Read<FinancialOwnedInvocationEnvelope>(input.Envelope);FinancialOwnedEnvelope.Validate(e);var construction=new FinancialConstructionOwnership(e.Subject,e.Worker.MutableDirectory,e.Worker.WorkerToken,e.AdapterPackage);try{var recipe=Read<FinancialCompositionRecipe>(input.Composition);FinancialCompositionRecipeRules.Validate(recipe,e.Subject);var prep=Read<ResearchPreparationRecipe>(input.PreparationRecipe);var startup=Read<FinancialAggregateStartupInput>(input.StartupInput);var nativeRequest=Read<NativeFeedOwnedRequest>(input.NativeRequest);
  var json=EsDailySnapshotJson.CreateOptions();var manifest=System.Text.Json.JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(WorkerV2Files.Read(e.Worker.ProfileManifest.Path,1048576),json)!;var policy=System.Text.Json.JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(e.Worker.EffectPolicy.Path,1048576),json)!;var t=manifest.TransportLimits!;var profile=SnapshotRuntimeProfiles.Resolve(e.Worker.ProfileManifest,e.Worker.Profile,policy,new(t.MaximumDepth,t.MaximumSnapshotBytes,t.MaximumCollectionCount));
  if(existingProfile is not null&&existingProfile.ManifestSha256!=profile.ManifestSha256)throw new InvalidDataException("FINANCIAL.CHILD.ORIGINAL_PROFILE_REQUIRED");if((existingOwner is null)!=(existingControl is null))throw new InvalidDataException("FINANCIAL.CHILD.ORIGINAL_OWNER_CONTROL_PAIR_REQUIRED");var admission=existingControl is null?FinancialPretradeAdmission.Open(e,profile):null;construction.Admission=admission;var budget=Read<AttemptBudgetIdentity>(e.Worker.OriginalBudget);var owner=existingOwner??SnapshotRuntimeProfiles.CreateOwner(profile,budget,_=>{});construction.Owner=owner;construction.OwnOwner=existingOwner is null;var control=existingControl??new FinancialOwnedWorkerControl(e,profile,owner,admission);construction.Control=control;construction.OwnControl=existingControl is null;if(owner.Identity!=budget||control.RunId!=e.Subject.RunId||control.Generation!=e.Subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.CHILD.ORIGINAL_BUDGET_CONTROL_REQUIRED");construction.Control=control;construction.OwnControl=existingControl is null;var protocol=existingControl is null?FinancialOriginalProtocolBinding.Acquire(control):FinancialOriginalProtocolBinding.BorrowExisting(control);construction.Protocol=protocol;
  var mapping=System.Text.Json.JsonSerializer.Deserialize<EsDailyClockMapping>(WorkerV2Files.Read(e.Worker.Clock.Path,1048576),json)!;FinancialCausalWorkRegistry? work=null;var clock=new SnapshotFinancialClock(mapping,e.Subject.RunId,e.Subject.ClockGeneration,new(recipe.MaximumClockTimers,recipe.MaximumClockCallbacks),ct=>work!.JoinCurrentFrameChildrenAsync(ct),recipe.InitialOriginalNanoseconds);construction.Clock=clock;work=new(clock,owner,recipe.MaximumCausalMessages,recipe.MaximumCausalDestinations,profile.Resources.QueueItems);
  var initialObservation=Read<CaseOwnedResourceObservationScope>(recipe.InitialObservationScope);FinancialNativeSessionOwner? nativeOwner=null;var nativeImage=Read<FinancialProtectionNativeRecipe>(e.NativeRecipe).NativeExecutable;var observedPackage=new SnapshotConsumedPackage(e.AdapterPackage,profile.Manifest.ProfileId,"BootstrapReady");construction.Package=observedPackage;observedPackage.RequireLoadedOwner(typeof(CaseResourceBackendOptions).Assembly);var helperHook=typeof(CaseResourceBackendOptions).GetProperty("SuperviseOwnedHelperIdentity",System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance);if(helperHook is null||helperHook.PropertyType!=typeof(Action<CaseOwnedProcessIdentity>)||helperHook.GetMethod?.IsPublic!=true||helperHook.SetMethod?.IsPublic!=true)throw new InvalidDataException("FINANCIAL.CHILD.LOADED_CASE_RESOURCES_HELPER_ABI_REQUIRED");var physical=existingOwner is null?new FinancialPhysicalLease(e.Subject,owner,observedPackage,()=>{var process=nativeOwner?.NativeProcessIdentity;return process is null?initialObservation:initialObservation with{Processes=initialObservation.Processes.Concat(new[]{new CaseOwnedProcessIdentity(process.ProcessId,process.StartedUtcTicks,process.ExecutablePath,nativeImage.Sha256,true)}).ToArray()};}):null;if(existingOwner is not null)observedPackage.Dispose();construction.Physical=physical;
  var sourceRecipe=Read<PreparedReadOnlySourceRecipe>(startup.PreparedConfiguration?.ReadOnlySources??new(prep.ReadonlySourceRecipe.Path,prep.ReadonlySourceRecipe.Bytes,prep.ReadonlySourceRecipe.Sha256));var held=await PreparedReadOnlySourceScope.OpenAsync(sourceRecipe,e.Subject.RunId,e.Subject.ControlGeneration,e.Subject.ClockGeneration,owner,token);construction.Held=held;var env=new ChildEnvironment(e.Worker.MutableDirectory);
  PinnedOriginalPreparedOwner? original=null;FinancialPreparedHistoryBinding? prepared=null;FinancialPreparedDeploymentBinding? preparedConfiguration=null;
  if(startup.PreparedConfiguration is{} declared)
  {
   WorkerV2Files.Verify(declared.DeploymentBody);WorkerV2Files.Verify(declared.DeploymentCommand);WorkerV2Files.Verify(declared.FundingRecipe);
   if(declared.SelectedExitAtrSeed is{} atrSeed&&atrSeed.OriginalSourceSha256!=startup.RawSourceSha256)throw new InvalidDataException("FINANCIAL.SELECTED_ATR.ORIGINAL_NATIVE_ARCHIVE_REQUIRED");
   preparedConfiguration=new(held,e.Worker.Case,declared.DeploymentBody,owner,clock){SelectedExitAtrSeed=declared.SelectedExitAtrSeed};
  }
  else
  {
   var calendar=new CmeFuturesMarketSessionCalendar();var binding=Read<PreparedOriginalOwnerBinding>(new(prep.Binding.Path,prep.Binding.Bytes,prep.Binding.Sha256));original=new PinnedOriginalPreparedOwner(recipe.OriginalPreparedOwnerRoot,prep.Fixture.Path,binding);construction.Original=original;
   var paths=sourceRecipe.Files.ToDictionary(x=>x.Sha256,x=>new PreparedHistoryInputBinding(x.Sha256,x.Bytes,x.Path),StringComparer.Ordinal);var common=Path.GetDirectoryName(sourceRecipe.Files[0].Path)!;while(sourceRecipe.Files.Any(x=>!Path.GetFullPath(x.Path).StartsWith(common+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))common=Path.GetDirectoryName(common)??throw new InvalidDataException("FINANCIAL.CHILD.ORIGINAL_ROOT");
   var route=PreparedHistoryReadOnlyRoute.Create(owner,clock,env,held);var reader=new PinnedOriginalPreparedArchiveReader(original,WorkerV2Files.Read(prep.OriginalManifest.Path,1048576),prep.ManifestSha256,paths,common,calendar,clock,env,route,e.Subject.RunId,e.Subject.ClockGeneration,sourceRecipe.MaximumFileBytes,held);var gate=new PreparedHistoryAssignedOnlyGate(e.Subject.RunId);prepared=new FinancialPreparedHistoryBinding(held,reader,gate,owner,clock);
  }
  var request=Read<RuntimeBindingRequest>(e.Worker.RuntimeBindings);var provision=Read<CaseResourceBackendReceipt>(recipe.Provisioning);var resources=new FinancialPrivateResourceBindings(request,provision,profile.Resources,Environment.GetEnvironmentVariable);var pg=await resources.CreateEstablishedPostgresAsync(owner,control,clock,token);construction.Postgres=pg;var config=new ConfigurationManager();foreach(var p in ResearchPreparationInputs.Configuration(prep))config[p.Key]=p.Value;var emulator=Read<FinancialEmulatorRecipe>(recipe.EmulatorRecipe);var observations=new SnapshotFinancialBrokerObservationContext(clock,work,e.Subject.AccountId);construction.Observations=observations;var setup=new FinancialCaseSetupInstallBinding(recipe.CaseSetupBlueprint,recipe.OpeningOperationId,recipe.OpeningSourceEventId,recipe.QualificationOperationId);
  if(startup.InMemoryPreparedReplay&&preparedConfiguration is null)throw new InvalidDataException("FINANCIAL.MEMORY.PREPARED_CONFIGURATION_REQUIRED");
  var memoryJournal=startup.InMemoryPreparedReplay?new Ifm.InMemoryCSharp.FinancialCommittedJournalCache(startup.SourceBinding.Session.CommandStream,startup.JournalLimits,16L*1024*1024,checked(startup.JournalLimits.MaximumFrames*4+16)):null;
  var root=preparedConfiguration is{} selected?FinancialRootRegistration.PreparePreparedConfiguration(config,env,NullLogger.Instance,e,profile,owner,clock,emulator,resources,recipe.Transport,pg,int.Parse(e.Subject.PortfolioId),int.Parse(e.Subject.FundId),observations,work,selected,setup,memoryJournal):FinancialRootRegistration.Prepare(config,env,NullLogger.Instance,e,profile,owner,clock,emulator,resources,recipe.Transport,pg,int.Parse(e.Subject.PortfolioId),int.Parse(e.Subject.FundId),observations,work,prepared!,setup);construction.Root=root;
  var resourceFence=FinancialResourceOwnerFenceDiagnostics.Wrap(()=>root.RequireActualResourceAccessAsync(owner.CleanupToken).GetAwaiter().GetResult(),e.Worker.MutableDirectory,()=>new{DeclaredSubject=e.Subject,ExactGlobalControl=ReferenceEquals(WorkerEpochProtocolScope.Current,control),GlobalControlType=WorkerEpochProtocolScope.Current?.GetType().FullName,ActualControlRunId=control.RunId,ActualControlGeneration=control.Generation,control.BusinessAdmissionEstablished,control.AdmissionClosed,OriginalCleanupCancellation=owner.CleanupToken.IsCancellationRequested,Supervision=owner.Snapshot(),ProfileBudget=owner.Profile});
  var access=new CaseAccessSession(Read<CaseAccessPolicy>(recipe.AccessPolicy),resourceFence);construction.Access=access;var nativeRecipe=Read<FinancialProtectionNativeRecipe>(e.NativeRecipe);var native=new FinancialNativeSessionOwner(e,profile,nativeRecipe,nativeRequest,clock,owner,control,access);nativeOwner=native;var bootstrap=new FinancialAggregateBootstrap(e,profile,owner,clock,work,control,root,native,nativeRecipe,startup);
  return new(e,owner,control,clock,work,root,native,bootstrap,held,original,access,pg,protocol,admission,physical){InMemoryPreparedReplay=startup.InMemoryPreparedReplay};
 }catch(Exception primary){throw await construction.FailAsync(primary);}
 }
 public void RequireOriginalProtocol()=>protocol.RequireOriginal();
 async Task<T> RunOwnedFrameAsync<T>(Func<CancellationToken,Task<T>> action,bool cleanup,CancellationToken token)
 {
  RequireOriginalProtocol();
  async Task<T> Frame(CancellationToken ct){
   FinancialCausalBarrier.Work? failedSource=null;FinancialRootFrameLease? failedSourceLease=null;
   var fromFailedSource=cleanup&&retainedFrame is null&&Bootstrap.RetainedSetupFrame is null&&Bootstrap.TryReadOriginalFailedSourceCleanupFrame(out failedSource,out failedSourceLease);
   if(fromFailedSource)retainedFailedSourceFrame=true;
   var fromBootstrap=retainedFrame is null&&Bootstrap.RetainedSetupFrame is not null;
   var frame=retainedFrame??Bootstrap.RetainedSetupFrame??failedSource??Work.BeginFrame(checked(Work.ReadQuiescentFrameSequence()+1));
   var prior=retainedLease??(fromBootstrap?Bootstrap.RetainedSetupLease:fromFailedSource?failedSourceLease:null);retainedFrame=frame;
   using(Work.EnterRoot(frame)){
    var reuse=prior is{JoinedAndReleased:false};var lease=reuse?prior!:await Root.BindActualFinancialFrameAsync(ct);retainedLease=lease;
    using var cleanupDatabase=cleanup&&reuse?await Root.BindActualPretradeCleanupDatabaseFrameAsync(ct):null;
    var actual=await action(ct);await lease.DrainAndReleaseAsync(ct);await Work.CompleteCurrentFrameAsync(ct);
    if(ReferenceEquals(frame,Bootstrap.RetainedSetupFrame))Bootstrap.MarkActualSetupCleanupCompleted(frame);
    if(retainedFailedSourceFrame){Bootstrap.MarkActualFailedSourceCleanupCompleted(frame,lease);retainedFailedSourceFrame=false;}
    retainedLease=null;retainedFrame=null;return actual;
   }
  }
  return cleanup?await Root.RunActualPretradeCleanupAsync(Frame,token):await Frame(token);
 }
 public async Task<System.Text.Json.JsonElement> StopPartialStartupAndJoinAsync(CancellationToken token)
 {var actual=await RunOwnedFrameAsync(Root.StopActualUnadmittedStartupAsync,true,token);await ReleaseActualOwnersAsync(token,true);return actual;}
 public Task<FinancialPretradeInspection> InspectAsync(CancellationToken token)=>RunOwnedFrameAsync(Root.ReadActualPretradeInspectionAsync,false,token);
 public async Task<FinancialPretradeInspection> StopAndJoinAsync(FinancialPretradeInspection prior,CancellationToken token)
 {var actual=await RunOwnedFrameAsync(ct=>Root.StopActualUntradedPretradeOwnersAsync(prior,ct),true,token);await ReleaseActualOwnersAsync(token);return actual;}
 async Task ReleaseActualOwnersAsync(CancellationToken token,bool allowCompletedFaults=false)
 {RequireOriginalProtocol();await Root.RunActualPretradeCleanupAsync(async cleanup=>{await Native.AbortUnadmittedStartupAsync(cleanup);await Bootstrap.ReleaseActualPreparedInputsAsync();await Root.DisposeAsync();return true;},token);await Clock.DisposeAsync();await HeldInputs.DisposeAsync();OriginalOwner?.Dispose();await Postgres.DisposeAsync();await Control.StopControlObservationAsync(token);Physical?.Stop();var cleanJoin=await Owner.JoinAsync(CancellationToken.None);var observedJoin=Owner.Snapshot();if(!cleanJoin&&(!allowCompletedFaults||observedJoin.UnjoinedEffects!=0||observedJoin.OwnedExpectedWaits!=0||observedJoin.UntrackedPhysicalEffects))throw new InvalidOperationException("FINANCIAL.CHILD.ACTUAL_JOIN_FAILED");Physical?.ReleaseAfterActualJoin();Access.Dispose();admission?.Dispose();this.protocol.Dispose();}
 sealed class ChildEnvironment(string path):IHostEnvironment{public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="IFM.FinancialPretradeOnly";public string ContentRootPath{get;set;}=path;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
}
