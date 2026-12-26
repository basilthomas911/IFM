using Ifm.ResearchNormalPreparation;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotPreparedHistoryNormalRoot;
using Ifm.SnapshotPreparedHistoryOwner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
namespace Ifm.SnapshotPreparationController;
public static partial class PreparationInvocationRunner
{
 public static async Task<PreparationInvocationEvidence> ExecuteAsync(WorkerPinnedFile invocation,CancellationToken token)
 {
  WorkerV2Files.Verify(invocation);var m=WorkerV2Files.ReadJson<PreparationInvocationManifest>(invocation.Path,1048576);
  if(m.Version!=1||m.Contract!="PreparationInvocation.v1"||!m.RootAdmitted||m.NormalEnvironment!="Backtesting"||m.Control is null)throw new InvalidDataException("PREPARATION.INVOCATION.EXPLICIT_ROOT_ADMISSION_REQUIRED");
  foreach(var pin in new[]{m.ComponentProfile,m.ConsumedPackage,m.RuntimeBindings,m.Provisioning,m.OriginalBudget,m.CommittedSources,m.Control})WorkerV2Files.Verify(pin);
  var profile=PreparationComponentProfile.Read(m.ComponentProfile);var input=PreparationInputs.Read(m.CommittedSources,m.InputRoot,profile);var r=input.Recipe;
  using var consumed=new SnapshotConsumedPackage(m.ConsumedPackage,PreparationComponentProfile.ProfileId);consumed.RequireLoadedOwner(typeof(PreparationInvocationRunner).Assembly);consumed.RequireLoadedOwner(typeof(PreparedHistoryRootFacade).Assembly);consumed.RequireLoadedOwner(System.Reflection.Assembly.GetEntryAssembly()!);
  var request=WorkerV2Files.ReadJson<RuntimeBindingRequest>(m.RuntimeBindings.Path,1048576);var provision=WorkerV2Files.ReadJson<CaseResourceBackendReceipt>(m.Provisioning.Path,1048576);var identity=WorkerV2Files.ReadJson<AttemptBudgetIdentity>(m.OriginalBudget.Path,1048576);
  if(identity.RunId!=request.RunId||identity.Generation!=request.Generation||identity.SubmittedRequestSha256!=request.RequestSha256)throw new InvalidDataException("PREPARATION.ORIGINAL_BUDGET_SUBJECT_REQUIRED");
  using var owner=new AttemptSupervisor(profile.Binding.Resources,identity,_=>{},TimeProvider.System);await using var control=new PreparationComponentControl(m.Control,owner,request.Validate().MutableDirectory);using var stop=CancellationTokenSource.CreateLinkedTokenSource(token,control.Stop,owner.AdmissionToken);token=stop.Token;
  var clock=new ReplayTimeProvider(ReplayInputMerge.ClockInstant(r.PreparationNs),new(request.RunId,request.Generation),profile.Binding.Resources.QueueItems);var barrier=new ReplayCausalBarrier(clock.Identity,profile.Binding.Resources.QueueItems);var causal=new ReplayCausalWorkRegistry(clock,barrier,profile.Binding.Resources.QueueItems,profile.Binding.Resources.InFlight);causal.RequireFrames();var root=barrier.BeginFrame(clock.Identity,1);
  string phase="OwnedInputs";string? failure=null;bool joined=false;ResearchPreparationActualResult? actual=null;PreparedHistoryRootFacade? facade=null;PreparedReadOnlySourceScope? held=null;PinnedOriginalPreparedOwner? original=null;BacktestingFileReplayProcess? native=null;Task<BacktestingFileReplayProcess>? starting=null;PreparedReadOnlySourceReceipt? originalsReceipt=null;PreparedDefinitionImportReceipt? definitionsReceipt=null;
  var poolObservations=new List<PreparationPoolSnapshot>();PreparedActualSetupDiagnostics? actualNormalDiagnostics=null;
  using(causal.EnterRoot(root))
  {
   try
   {
    var scopeRecipe=Read<PreparedReadOnlySourceRecipe>(r.ReadonlySourceRecipe);held=await PreparedReadOnlySourceScope.OpenAsync(scopeRecipe,request.RunId,request.Generation,clock.WorkerGenerationId,owner,token);originalsReceipt=held.Receipt;
    var env=new PreparationEnvironment(request.Validate().MutableDirectory);var calendar=new CmeFuturesMarketSessionCalendar();var binding=Read<PreparedOriginalOwnerBinding>(r.Binding);original=new(profile.Preparation.OriginalOwnerModuleRoot,r.Fixture.Path,binding);
    var bound=scopeRecipe.Files.ToDictionary(x=>x.Sha256,x=>new PreparedHistoryInputBinding(x.Sha256,x.Bytes,x.Path),StringComparer.Ordinal);var common=Path.GetDirectoryName(scopeRecipe.Files[0].Path)!;while(scopeRecipe.Files.Any(x=>!Path.GetFullPath(x.Path).StartsWith(common+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))common=Path.GetDirectoryName(common)??throw new InvalidDataException("PREPARATION.ORIGINAL_SOURCE_ROOT_REQUIRED");
    var route=PreparedHistoryReadOnlyRoute.Create(owner,clock,env,held);var reader=new PinnedOriginalPreparedArchiveReader(original,WorkerV2Files.Read(r.OriginalManifest.Path,1048576),r.ManifestSha256,bound,common,calendar,clock,env,route,request.RunId,clock.WorkerGenerationId,scopeRecipe.MaximumFileBytes,held);var gate=new PreparedHistoryAssignedOnlyGate(request.RunId);
    var bindings=new FinancialPrivateResourceBindings(request,provision,profile.Binding.Resources,Environment.GetEnvironmentVariable,PreparedPostgresPoolIdentity.NormalCompiledDefault120);var verified=await bindings.VerifyPreparedPostgresAsync(owner,token);
    var config=new ConfigurationManager();foreach(var pair in ResearchPreparationInputs.Configuration(r))config[pair.Key]=pair.Value;
    facade=PreparedHistoryRootRegistration.Prepare(config,env,NullLogger.Instance,new(1,true,request.RunId,request.Generation,clock.WorkerGenerationId,held.Receipt.RecipeSha256),clock,owner,bindings,profile.Manifest.Nats,verified,held,reader,gate,barrier,causal);
    poolObservations.Add(PreparationPoolDiagnostics.Capture("VerifiedOwnedBindings"));
    phase="ActualMetadataActors";await facade.StartAsync(1,token);await control.MetadataActorsReadyAndAwaitRunningAsync(token);control.RequireRunning();
    phase="ActualNativeDefinitionProjection";native=await StartNativeAsync(profile,request,r,clock,owner,token,value=>starting=value);
    var originalDefinition=r.OriginalDefinition??throw new InvalidDataException("PREPARATION.GENUINE_DEFINITION_ABSENT");var preparedDefinition=r.PreparedDefinition??throw new InvalidDataException("PREPARATION.GENUINE_DEFINITION_ABSENT");
    definitionsReceipt=await facade.ImportActualDefinitionsAsync(new(1,r.ValueDate,r.Contract,profile.Preparation.NativeSubject.ProviderSymbol,profile.Preparation.NativeSubject.Instrument,profile.Preparation.NativeSubject.Publisher,new(originalDefinition.Path,originalDefinition.Bytes,originalDefinition.Sha256),new(profile.Preparation.NativeSubject.Dataset,originalDefinition.Sha256,preparedDefinition.Path,preparedDefinition.Bytes,preparedDefinition.Sha256),profile.Preparation.NativeExecutable),native,token);WorkerV2Files.WriteImmutable(Path.Combine(request.Validate().MutableDirectory,"actual-definition-import.json"),definitionsReceipt);
    poolObservations.Add(PreparationPoolDiagnostics.Capture("ActualDefinitionImported"));
    phase="ActualNormalHistoryAndAssignedExport";actual=await ResearchPreparationInputs.RunAsync(facade,r,new(request.RunId,request.Generation,clock.WorkerGenerationId,clock.WorkerGenerationId),calendar,clock,token);
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.PhysicalTime);using var drainStop=CancellationTokenSource.CreateLinkedTokenSource(token,owner.CleanupToken,deadline.Token);var drain=barrier.WaitForChildrenAsync(root,drainStop.Token);owner.TrackExpectedWait(drain);await drain;root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(token);phase="NormalPreparationComplete";actualNormalDiagnostics=new(facade.ReadActualNormalDiagnostics(),false,true,actual.ActualImport.ActualAssignedDeployment,null){NormalEventTransport=facade.ReadActualNormalEventTransport()};
   }
   catch(Exception e){failure=e.ToString();poolObservations.Add(PreparationPoolDiagnostics.Capture("PrimaryFailure"));if(facade is not null)actualNormalDiagnostics=await facade.ReadActualSetupDiagnosticsAsync(owner.CleanupToken);}
   finally
   {
    try{if(starting is{} pending&&native is null)native=await pending.WaitAsync(owner.CleanupToken);if(native is not null)await native.DisposeAsync();}catch(Exception e){failure=(failure??"")+";NativeCleanup:"+e;}
    try{if(facade is not null)await facade.DisposeAsync();}catch(Exception e){failure=(failure??"")+";RootCleanup:"+e;}
    try{original?.Dispose();}catch(Exception e){failure=(failure??"")+";OriginalOwnerCleanup:"+e;}try{if(held is not null)await held.DisposeAsync();}catch(Exception e){failure=(failure??"")+";HeldInputsCleanup:"+e;}joined=await owner.JoinAsync(CancellationToken.None);if(facade is not null&&actualNormalDiagnostics is not null)actualNormalDiagnostics=actualNormalDiagnostics with{Log=facade.ReadActualNormalDiagnostics(),NormalEventTransport=facade.ReadActualNormalEventTransport()};
   }
  }
  return new("PreparationInvocationEvidence.v1",phase,actual,owner.Snapshot(),joined,failure,false,false,originalsReceipt,definitionsReceipt,causal.CapturePendingWork(),poolObservations.ToArray(),actualNormalDiagnostics);
 }
 static async Task<BacktestingFileReplayProcess> StartNativeAsync(PreparationComponentProfile p,RuntimeBindingRequest r,ResearchPreparationRecipe recipe,ReplayTimeProvider clock,AttemptSupervisor owner,CancellationToken token,Action<Task<BacktestingFileReplayProcess>> retain)
 {
  var image=p.Preparation.NativeExecutable;WorkerV2Files.Verify(image);var mutable=Path.Combine(r.Validate().MutableDirectory,"native-definition");Directory.CreateDirectory(mutable);
  var admitted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  async Task<BacktestingFileReplayProcess> StartAfterOwnershipAsync(){await admitted.Task.ConfigureAwait(false);return await Task.Run(()=>new BacktestingFileReplayProcess(new ReplayLocalFile(image.Path,image.Bytes,image.Sha256),mutable,r.RunId,r.Generation,clock.WorkerGenerationId,recipe.ValueDate,clock.GetUtcNow(),TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.AdmissionToken,initialSessionEpoch:clock.WorkerGenerationId,lane:1,observedStarted:id=>WorkerV2Files.WriteImmutable(Path.Combine(mutable,"actual-native-start.json"),id)),CancellationToken.None).ConfigureAwait(false);}
  var starting=StartAfterOwnershipAsync();retain(starting);try{owner.TrackEstablishedEffect(starting);admitted.SetResult();}catch(Exception e){admitted.TrySetException(e);throw;}
  return await owner.RunIoAsync(_=>starting,token);

 }
 static T Read<T>(PreparationFilePin pin){WorkerV2Files.Verify(new(pin.Path,pin.Bytes,pin.Sha256));return WorkerV2Files.ReadJson<T>(pin.Path,1048576);}
 sealed class PreparationEnvironment(string root):IHostEnvironment
 {public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="IFM.ClosedNormalPreparation";public string ContentRootPath{get;set;}=root;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
}
