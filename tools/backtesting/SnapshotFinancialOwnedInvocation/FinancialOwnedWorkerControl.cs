using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public sealed record FinancialOwnedControlReply(int Version,string Contract,Guid RunId,long Generation,Guid WorkerToken,Guid OperationId,long ControllerEpoch,string Status,bool EntriesClosed,bool FinancialOwnersBound,bool BusinessAdmitted,string ProfileSha256,string PackageSha256,WorkerV2FinalCut? Cut);
/// <summary>Actual epoch/command owner. Existing runtime qualification gate still blocks financial activation.</summary>
public sealed class FinancialOwnedWorkerControl:IFinancialOwnedWorkerControl,IAsyncDisposable
{
 FinancialRuntimeQualificationReceipt? activeQualification;readonly FinancialStartupIntentKind intent;FinancialPretradeAdmission? pretrade;readonly SnapshotRuntimeProfileBinding binding;readonly FinancialOwnedInvocationEnvelope envelope;readonly AttemptSupervisor owner;readonly WorkerReadOnlyControllerFence fence;readonly CancellationTokenSource stopped=new(),pumpStop=new();readonly TaskCompletionSource start=new(TaskCreationOptions.RunContinuationsAsynchronously);readonly object gate=new();readonly ITimer heartbeat;
 Task? pulse,pump;bool entriesClosed,business,bound,disposed;WorkerV2FinalCut? cut;Exception? fault;
 FinancialInMemoryActionCapture? inMemoryCapture;WorkerPinnedFile? publishedReadiness;
 FinancialPreparedOwners? actualPreparedOwners;readonly HashSet<Guid> boundActualActions=[];
 Guid actualProducerEpoch;FinancialSealedSourceCut? actualEntrySeal;FinancialNativeDrainBoundary? actualDrain;
 public FinancialNativeDrainBoundary? LastFinancialDrainBoundary{get{lock(gate)return actualDrain is null?null:FinancialNativeDrainRules.Copy(actualDrain);}}
 public Guid RunId=>envelope.Subject.RunId;public long Generation=>envelope.Subject.ControlGeneration;public bool AdmissionClosed{get{lock(gate)return entriesClosed||!business;}}public bool BusinessAdmissionEstablished{get{lock(gate)return business;}}public CancellationToken StopAdmission=>stopped.Token;public CancellationToken StartupCancellation=>stopped.Token;public WorkerV2FinalCut? LastCut{get{lock(gate)return cut is null?null:cut with{Sources=cut.Sources.ToArray()};}}
 public FinancialOwnedWorkerControl(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,FinancialPretradeAdmission? pretrade=null)
 {
  FinancialOwnedEnvelope.Validate(envelope);if(pretrade is null){FinancialStartupIntentRules.RequirePromotion(FinancialStartupIntentRules.Require(envelope,binding).Kind,true);activeQualification=FinancialRuntimeQualification.Require(binding,envelope,envelope.AdapterQualification,FinancialQualificationUse.ActiveRun);}else pretrade.Require(envelope.Subject,binding);this.pretrade=pretrade;intent=pretrade?.Intent??FinancialStartupIntentKind.PrepareThenActivate;this.envelope=envelope;this.owner=owner;this.binding=binding;
  if(owner.Identity.RunId!=RunId||owner.Identity.Generation!=Generation||owner.Identity.StartOperationId!=envelope.Worker.Subject.StartOperationId)throw new InvalidDataException("FINANCIAL.CONTROL.ORIGINAL_SUBJECT");
  fence=new(envelope.Worker.Subject);fence.RequireLaunch(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);if(!WorkerV2Files.AuthenticateProcess(envelope.Worker.Controller))throw new InvalidDataException("FINANCIAL.CONTROL.ACTUAL_PARENT_REQUIRED");
  WorkerV2Files.WriteImmutable(At("financial-worker-ownership.json"),new{Contract="FinancialOwnedWorker.v1",Subject=envelope.Subject,WorkerToken=envelope.Worker.WorkerToken,Actual=WorkerV2Files.CurrentProcess(),Profile=envelope.Worker.ProfileManifest,Package=envelope.Worker.Package,FinancialReadiness=false});
  heartbeat=owner.PhysicalTime.CreateTimer(_=>StartPulse(),null,TimeSpan.Zero,TimeSpan.FromMilliseconds(25));
 }
 string At(string name)=>WorkerV2Files.Within(envelope.Worker.ProtocolDirectory,Path.Combine(envelope.Worker.ProtocolDirectory,name));
 void StartPulse(){lock(gate){if(disposed||pulse is{IsCompleted:false})return;pulse=Task.Run(()=>{try{if(!WorkerV2Files.IsAlive(envelope.Worker.Controller))throw new InvalidOperationException("FINANCIAL.CONTROL.PARENT_EXITED");fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);}catch(Exception error){lock(gate){fault??=error;SealEntries("Parent or epoch fenced");}}});owner.TrackExpectedWait(pulse);}}
 public void BindActualPreparedOwners(FinancialPreparedOwners prepared)
 {
  lock(gate){if(activeQualification is{} q&&(prepared.NativeProcess!=q.Prepared.NativeProcess||prepared.ActualProducerEpoch!=q.Prepared.ActualProducerEpoch))throw new InvalidDataException("FINANCIAL.CONTROL.NEW_OWNER_REQUIRES_NEW_STARTUP_QUALIFICATION");if(entriesClosed||bound||prepared.Subject!=envelope.Subject||prepared.ActualProducerEpoch==Guid.Empty||!WorkerV2Files.AuthenticateProcess(prepared.NativeProcess))throw new InvalidDataException("FINANCIAL.CONTROL.ACTUAL_OWNERS_REQUIRED");foreach(var p in new[]{prepared.ActualNativeReadiness,prepared.ActualClockOwnership,prepared.ActualProtectionAdmission,prepared.ActualFinancialScope}){WorkerV2Files.Within(envelope.Worker.MutableDirectory,p.Path);WorkerV2Files.Verify(p);}FinancialPreparedTemplateRules.Require(envelope,prepared,binding);if(prepared.PreparedTemplateInputs is{} template)inMemoryCapture=new(envelope,template,binding);actualPreparedOwners=prepared;actualProducerEpoch=prepared.ActualProducerEpoch;bound=true;}
 }
 public void BindActualRunQualification(WorkerPinnedFile actualReceipt)
 {lock(gate){FinancialStartupIntentRules.RequirePromotion(intent,actualPreparedOwners is not null);if(business||entriesClosed||activeQualification is not null)throw new InvalidOperationException("FINANCIAL.STARTUP.ONE_CURRENT_RUN_QUALIFICATION_REQUIRED");var q=FinancialRuntimeQualification.Require(binding,envelope,actualReceipt,FinancialQualificationUse.ActiveRun);if(q.Prepared!=actualPreparedOwners)throw new InvalidDataException("FINANCIAL.STARTUP.ORIGINAL_PREPARED_OWNERS_REQUIRED");activeQualification=q;}}
 public FinancialActualActionBindingReceipt BindActualActionInputs(WorkerPinnedFile actualInputs)
 {
  lock(gate){if(disposed||fault is not null||entriesClosed||!business||!bound||actualPreparedOwners?.PreparedTemplateInputs is not{} prepared)throw new InvalidDataException("FINANCIAL.CONTROL.ACTUAL_RUNNING_POST_ACK_ACTION_REQUIRED");fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId,true);owner.RequireAdmission();
   var verified=FinancialActualActionInputRules.Require(envelope,prepared,actualProducerEpoch,actualInputs,binding);var id=verified.Inputs.ActionId;if(!boundActualActions.Add(id))throw new InvalidOperationException("FINANCIAL.CONTROL.ACTUAL_ACTION_ALREADY_ATTEMPTED_NO_REPLAY");
   var receipt=new FinancialActualActionBindingReceipt(id,actualInputs,verified.Origin.Status,verified.Origin.Status==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyFieldStatus.Present?"PostAcknowledgementActualOriginBound":"PostAcknowledgementOriginUnavailable");WorkerV2Files.WriteImmutable(At("financial-action-"+id.ToString("N")+".json"),receipt);return receipt;
  }
 }
 public FinancialCapturedAction CaptureActualAction(Guid actionId,FinancialActualActionOriginReceipt origin,FinancialActualFinancialExport export)
 {
  lock(gate){RequireCapturedActionAdmission();return inMemoryCapture!.Capture(actionId,actualProducerEpoch,origin,export);}
 }
 public FinancialCapturedActionBindingReceipt BindActualActionInputs(FinancialCapturedAction action)
 {
  lock(gate){RequireCapturedActionAdmission();inMemoryCapture!.Require(action,actualProducerEpoch);if(!boundActualActions.Add(action.ActionId))throw new InvalidOperationException("FINANCIAL.CONTROL.ACTUAL_ACTION_ALREADY_ATTEMPTED_NO_REPLAY");return new(action.ActionId,action.Origin.Status);}
 }
 void RequireCapturedActionAdmission()
 {
  if(disposed||fault is not null||entriesClosed||!business||!bound||inMemoryCapture is null)throw new InvalidDataException("FINANCIAL.CONTROL.ACTUAL_RUNNING_CAPTURE_REQUIRED");fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId,true);owner.RequireAdmission();
 }
 public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();pretrade?.RequireEffect(effect);lock(gate){if(pretrade is not null){if(fault is not null)throw new InvalidOperationException("FINANCIAL.PRETRADE.FENCED",fault);if(entriesClosed&&effect is not(WorkerEpochEffect.Shutdown or WorkerEpochEffect.ReconcileAtCut))throw new OperationCanceledException(stopped.Token);fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);if(effect is WorkerEpochEffect.Shutdown or WorkerEpochEffect.ReconcileAtCut)owner.CleanupToken.ThrowIfCancellationRequested();else owner.RequireAdmission();if(effect==WorkerEpochEffect.PublishReadiness){if(!bound)throw new InvalidDataException("FINANCIAL.PRETRADE.OWNERS_NOT_BOUND");if(intent==FinancialStartupIntentKind.PrepareThenActivate){if(activeQualification is null||actualPreparedOwners is null)throw new InvalidDataException("FINANCIAL.PRETRADE.CURRENT_RUN_QUALIFICATION_REQUIRED");FinancialRuntimeQualification.RequireBoundRuntime(activeQualification,envelope,binding);if(activeQualification.Prepared!=actualPreparedOwners)throw new InvalidDataException("FINANCIAL.PRETRADE.ORIGINAL_QUALIFIED_OWNERS_REQUIRED");PublishActualBoundReadiness();}}return ValueTask.CompletedTask;}if(!Enum.IsDefined(effect))throw new InvalidDataException("FINANCIAL.CONTROL.UNKNOWN_EFFECT");var established=FinancialWorkerCommandRules.IsEstablishedExitEffect(effect,bound,business);
   if(fault is not null&&!established)throw new InvalidOperationException("FINANCIAL.CONTROL.FENCED",fault);if(entriesClosed&&!established)throw new OperationCanceledException(stopped.Token);
   if(entriesClosed&&established){fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);owner.CleanupToken.ThrowIfCancellationRequested();return ValueTask.CompletedTask;}
   if(effect is WorkerEpochEffect.Startup or WorkerEpochEffect.PrepareHistory or WorkerEpochEffect.PublishReadiness){fence.RequireLaunch(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);owner.RequireAdmission();if(effect==WorkerEpochEffect.PublishReadiness){if(!bound)throw new InvalidDataException("FINANCIAL.CONTROL.OWNERS_NOT_BOUND");PublishActualBoundReadiness();}}
   else{if(!business)throw new InvalidOperationException("FINANCIAL.CONTROL.NOT_RUNNING");fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId,true);owner.RequireAdmission();}
  }return ValueTask.CompletedTask;
 }
 void PublishActualBoundReadiness()
 {
  if(publishedReadiness is{} original){WorkerV2Files.Verify(original);return;}
  var path=At("financial-owners-bound.json");WorkerV2Files.WriteImmutable(path,Reply(envelope.Worker.Subject.StartOperationId,"FinancialOwnersBound_TradeReadinessNotInferred"));var bytes=WorkerV2Files.Read(path,65536);publishedReadiness=new(path,bytes.Length,WorkerV2Files.Hash(bytes));
 }
 public void RequireOriginalEnvelope(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding profile){if(!ReferenceEquals(e,envelope)&&e!=envelope)throw new InvalidDataException("FINANCIAL.CONTROL.ORIGINAL_ENVELOPE_INSTANCE_REQUIRED");RequireStartupQualification(profile);}
 public void RequireStartupQualification(SnapshotRuntimeProfileBinding actual){if(pretrade is null)FinancialRuntimeQualification.RequireBoundRuntime(activeQualification??throw new InvalidOperationException("FINANCIAL.CONTROL.QUALIFICATION_REQUIRED"),envelope,actual);else pretrade.Require(envelope.Subject,actual);}
 public Task WaitForInitialStartAsync(CancellationToken token)=>start.Task.WaitAsync(token);
 void SealEntries(string reason){if(entriesClosed)return;entriesClosed=true;stopped.Cancel();owner.SealAdmission("FINANCIAL.CONTROL."+reason);}
 public void BeginAdmittedFrame(){RequireAsync(WorkerEpochEffect.AdmitFrame,default).GetAwaiter().GetResult();}
 public void ObserveQuiescentBoundary(WorkerV2FinalCut value){lock(gate){if(entriesClosed)throw new InvalidOperationException("FINANCIAL.CONTROL.ENTRY_CUT_SEALED");if(cut is{} previous&&(value.FrameSequence<previous.FrameSequence||value.BusinessUtc<previous.BusinessUtc))throw new InvalidDataException("FINANCIAL.CONTROL.CUT_REGRESSION");cut=value with{Sources=value.Sources.ToArray()};owner.ObserveProgress("FinancialActualQuiescentCut",value.FrameSequence);}}
 public void ObserveActualEntrySeal(FinancialSealedSourceCut value)
 {
  lock(gate)
  {
   if(!bound||!business||cut is null||value.Subject!=envelope.Subject||value.Cut is null||!FinancialNativeDrainRules.SameCut(cut,value.Cut))throw new InvalidDataException("FINANCIAL.CONTROL.ACTUAL_ENTRY_SEAL_REQUIRED");
   fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);owner.CleanupToken.ThrowIfCancellationRequested();
   WorkerV2Files.Within(envelope.Worker.MutableDirectory,value.ActualSealReceipt.Path);WorkerV2Files.Verify(value.ActualSealReceipt);
   if(actualEntrySeal is not null&&actualEntrySeal.ActualSealReceipt!=value.ActualSealReceipt)throw new InvalidDataException("FINANCIAL.CONTROL.ENTRY_SEAL_CHANGED");
   actualEntrySeal=value with{Cut=FinancialNativeDrainRules.CopyCut(value.Cut)};SealEntries("Actual entry producer sealed");
  }
 }
 public void ObserveActualFinancialDrainBoundary(FinancialNativeDrainBoundary value)
 {
  lock(gate)
  {
   if(!bound||!business||!entriesClosed||actualEntrySeal is null||cut is null||value.EntrySeal.ActualSealReceipt!=actualEntrySeal.ActualSealReceipt)throw new InvalidDataException("FINANCIAL.CONTROL.ESTABLISHED_SEALED_DRAIN_REQUIRED");
   fence.RequireCurrent(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId);owner.CleanupToken.ThrowIfCancellationRequested();
   WorkerV2Files.Verify(actualEntrySeal.ActualSealReceipt);
   FinancialNativeDrainRules.Require(envelope.Subject,actualProducerEpoch,cut,value,actualDrain);
   actualDrain=FinancialNativeDrainRules.Copy(value);owner.ObserveProgress("FinancialActualDrainBoundary",value.ActualDrainCut.FrameSequence);
  }
 }
 FinancialOwnedControlReply Reply(Guid operation,string status)=>new(1,"FinancialOwnedWorker.v1",RunId,Generation,envelope.Worker.WorkerToken,operation,envelope.Worker.ControllerEpoch,status,entriesClosed||!business,bound,business,envelope.Worker.ProfileManifest.Sha256,envelope.Worker.Package.Sha256,LastCut);
 public FinancialOwnedControlReply Handle(WorkerV2Command command)
 {
  lock(gate){var w=envelope.Worker;FinancialWorkerCommandRules.Validate(envelope,command);fence.RequireCurrent(w.ControllerEpoch,w.ControllerId);
   if(command.Kind==WorkerV2CommandKind.Replay){if(pretrade is not null)FinancialStartupIntentRules.RequirePromotion(intent,activeQualification is not null);if(entriesClosed||business||!bound||command.OperationId!=WorkerV2OperationIds.Replay(w.Subject.StartOperationId))throw new InvalidDataException("FINANCIAL.CONTROL.ONE_START_ONLY");fence.RequireCurrent(w.ControllerEpoch,w.ControllerId,true);pretrade=null;business=true;start.TrySetResult();return Reply(command.OperationId,"InitialStartAccepted");}
   if(command.Kind is WorkerV2CommandKind.Seal or WorkerV2CommandKind.Shutdown){SealEntries("Controller stop");return Reply(command.OperationId,"EntriesSealed_EstablishedFinancialDrainRequired");}
   if(command.Kind==WorkerV2CommandKind.AuthenticateAndFence){SealEntries("NoStrategyReplay");return Reply(command.OperationId,"Fenced_NoStrategyReplay");}
   return Reply(command.OperationId,"Inspected");
  }
 }
 public Task RunCommandsAsync(){lock(gate){if(pump is null){pump=PumpAsync();owner.TrackExpectedWait(pump);}return pump;}}
 async Task PumpAsync(){try{Directory.CreateDirectory(At("commands"));Directory.CreateDirectory(At("replies"));var inbox=new FinancialCommandInbox(owner.Profile.QueueItems);while(!pumpStop.IsCancellationRequested){foreach(var path in inbox.ReadPaths(At("commands"))){var bytes=WorkerV2Files.Read(path,16384);WorkerV2Files.RejectDuplicateProperties(bytes);var c=System.Text.Json.JsonSerializer.Deserialize<WorkerV2Command>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.CONTROL.COMMAND_REQUIRED");if(inbox.Observe(c.OperationId,bytes))WorkerV2Files.WriteImmutable(At("replies/"+c.OperationId.ToString("N")+".json"),Handle(c));}await Task.Delay(25,pumpStop.Token);}}catch(OperationCanceledException)when(pumpStop.IsCancellationRequested){} }
 public async ValueTask StopControlObservationAsync(CancellationToken token){lock(gate){if(disposed)return;disposed=true;pumpStop.Cancel();}await heartbeat.DisposeAsync();Task? current;Task? commands;lock(gate){current=pulse;commands=pump;}if(current is not null)await current.WaitAsync(TimeSpan.FromSeconds(owner.Profile.JoinSeconds),token);if(commands is not null)await commands.WaitAsync(TimeSpan.FromSeconds(owner.Profile.JoinSeconds),token);}
 public async ValueTask DisposeAsync(){await StopControlObservationAsync(owner.CleanupToken);stopped.Dispose();pumpStop.Dispose();}
}
