using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotControllerProbe;
internal static partial class PrivateControllerRun
{
 static async Task<int> DriveAsync(CaseController controller,SnapshotWorkerLaunchFactory materializer,SnapshotControlSupervision budgets,PrivateControllerEnvironment environment,SnapshotBootstrapAdmission gate,SnapshotPreflightArtifacts artifacts,string capability,CancellationToken token)
 {
  try{
   var initial=await controller.ReadStatusAsync(capability,token);
   await controller.StartAsync(new(Guid.NewGuid(),ControllerEvidenceGuards.ExpectedAttemptRevision(initial),new JsonObject{{"schemaVersion",2},{"caseSha256",artifacts.Case.Sha256}}),capability,token);
   var state=await controller.ReadStatusAsync(capability,token);var accepted=state.Current??throw new InvalidDataException("No actual accepted attempt");
   await controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,capability,token);
   state=await controller.ReadStatusAsync(capability,token);var current=state.Current!;
   if(current.Phase==ControlPhase.Running){
    var plan=await materializer.ResolveAsync(new(current.RunId,current.Generation,current.SubmittedRequestSha256,current.ResolvedCaseSha256,current.OwnerEpoch),token);
    var invocation=WorkerV2Files.ReadJson<SnapshotWorkerInvocation>(plan.Invocation.Path,1048576);
    var terminal=Path.Combine(invocation.ProtocolDirectory,"snapshot-worker-exit.json");
    while(!File.Exists(terminal)){budgets.Find(current.RunId,current.Generation)!.Owner.RequireAdmission();await Task.Delay(10,token);}
    var resultPath=Path.Combine(invocation.ProtocolDirectory,"snapshot-scenario-result.json");
    var completed=File.Exists(resultPath)&&WorkerV2Files.ReadJson<JsonObject>(resultPath)["ExecutionCompleted"]?.GetValue<bool>()==true;
    completed=completed&&await environment.DecisionRecordingCompleteAsync(current.RunId,current.Generation,token);
    if(completed)await controller.ReportEndOfFileAsync(current.RunId,current.Generation,current.WorkerIdentity!,capability,token);
    else await controller.ReportFailureAsync(current.RunId,current.Generation,ControlCloseReason.Failure,"Actual worker reported incomplete snapshot execution",capability,token);
   }
   state=await controller.ReadStatusAsync(capability,token);current=state.Current!;
   var safeTerminal=current.Phase==ControlPhase.Terminal&&current.Worker==ControlWorkerState.Joined&&current.Evidence==ControlEvidenceState.Complete&&current.Reconciliation==ControlReconciliation.NotRequired;
   var executionComplete=safeTerminal&&current.Outcome==ControlOutcome.Passed;
   var admin=SupervisionProfile.Read(WorkerV2Files.Read(gate.AdministrativeResources.Path,1048576),gate.AdministrativeResources.Sha256);
   using var administrativeDeadline=ControllerEvidenceGuards.CreateAdministrativeCleanupScope(admin.CleanupSeconds);
   if(safeTerminal){environment.StopResourceMonitoring();await controller.ResetAsync(new(Guid.NewGuid(),current.RunId,current.Generation,current.Revision),capability,administrativeDeadline.Token);}
   await environment.WriteEvidenceAsync(new{Schema="IFM.SP10.OwnedSnapshotControllerExecution.v1",ExecutionCompleted=executionComplete,DecisionAcceptanceQualified=false,ExpectedAssertionsPending=true,FinancialLifecycleExecuted=false,DevelopmentStarted=false,ControllerManifest=gate.ControllerManifest,WorkerManifest=gate.WorkerManifest,Case=artifacts.Case,State=await controller.ReadStatusAsync(capability,administrativeDeadline.Token),Resources=environment.Evidence,AccessObservations=environment.AccessObservations,ResourceMonitoring=environment.ResourceMonitoringSummary,ResourceScopes=environment.ResourceScopeObservations,ControlStoreReadMeasurements=environment.Store.CurrentReadMeasurements,HeadPublicationMeasurements=environment.Store.HeadPublicationMeasurements,EffectFenceMeasurements=ControllerEffectFence.Observe(environment.Store)});
   return executionComplete?0:2;
  }catch(Exception error){
   try{var state=await controller.ReadStatusAsync(capability);if(state.Current is{Phase:not ControlPhase.Terminal} active)await controller.ReportFailureAsync(active.RunId,active.Generation,ControlCloseReason.Failure,"Controller fixture failed; owned resources retained",capability);}catch{}
   await environment.WriteEvidenceAsync(new{Schema="IFM.SP10.OwnedSnapshotControllerExecution.v1",ExecutionCompleted=false,DecisionAcceptanceQualified=false,Failure=error is CaseControlException c?c.Code:error is InvalidDataException?error.Message:error.GetType().Name,FinancialLifecycleExecuted=false,DevelopmentStarted=false,Resources=environment.Evidence,AccessObservations=environment.AccessObservations,ControlStoreReadMeasurements=environment.Store.CurrentReadMeasurements,HeadPublicationMeasurements=environment.Store.HeadPublicationMeasurements,EffectFenceMeasurements=ControllerEffectFence.Observe(environment.Store)});return 2;
  }
 }
}
