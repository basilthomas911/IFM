using Ifm.SnapshotNormalQualification;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
public static partial class PreparationOwnerRunner
{
 static async Task<int> DriveAsync(CaseController controller,PreparationOwnedProcessBoundary boundary,SnapshotControlSupervision budgets,PreparationW04Resources resources,PreparationOwnerAdmission a,PreparationComponentProfile profile,PreparationDecodedInput sources,SnapshotConsumedPackage ownerPackage,SnapshotConsumedPackage childPackage,string capability,string evidencePath,CancellationToken token)
 {
  string? failure=null;bool completed=false,retired=false,physicalJoined=false;CaseControlState? state=null;IDisposable? monitor=null;PreparationSourceResourceMonitor? watch=null;
  using var sampler=new PreparationOwnedProcessSampler(TimeSpan.FromSeconds(Math.Min(5,profile.Binding.Resources.IoSeconds)));var actualOwner=WorkerV2Files.CurrentProcess();
  try
  {
   await controller.StartAsync(new(Guid.NewGuid(),0,new JsonObject{{"schemaVersion",2},{"caseSha256",sources.InputPin.Sha256}}),capability,token);state=await controller.ReadStatusAsync(capability,token);var accepted=state.Current??throw new InvalidDataException("NORMAL.OWNER.NO_ACCEPTED_ATTEMPT");
   var monitored=new ControlAttemptAddress(accepted.RunId,accepted.Generation,accepted.SubmittedRequestSha256,accepted.ResolvedCaseSha256,accepted.OwnerEpoch,accepted.StartOperationId);
   var physical=budgets.Find(accepted.RunId,accepted.Generation)!.Owner;var originalFiles=WorkerV2Files.ReadJson<Ifm.SnapshotPreparedHistoryOwner.PreparedReadOnlySourceRecipe>(sources.Recipe.ReadonlySourceRecipe.Path,1048576);var originalBinding=WorkerV2Files.ReadJson<Ifm.SnapshotPreparedHistoryOwner.PreparedOriginalOwnerBinding>(sources.Recipe.Binding.Path,1048576);var originalModules=originalBinding.Modules.Select(m=>new WorkerPinnedFile(Path.Combine(profile.Preparation.OriginalOwnerModuleRoot,m.Name),m.Bytes,m.Sha256));watch=new PreparationSourceResourceMonitor(physical,originalFiles,ownerPackage.Manifest.Files.Concat(childPackage.Manifest.Files).Concat(originalModules).Append(profile.Preparation.NativeExecutable));
   monitor=watch.BeginMonitoringResources(()=>{var scope=resources.MonitoringScope(monitored);return(sampler.Read(scope,[actualOwner,..boundary.ObservedChildren()]),scope.DiskScopes,scope.RemainingMandatoryOriginalBytes);});
   await controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,capability,token);state=await controller.ReadStatusAsync(capability,token);var current=state.Current!;
   if(current.Phase==ControlPhase.Running)
   {
    var address=new ControlAttemptAddress(current.RunId,current.Generation,current.SubmittedRequestSha256,current.ResolvedCaseSha256,current.OwnerEpoch,current.StartOperationId);
    while(!boundary.HasExited(address)){budgets.Find(current.RunId,current.Generation)!.Owner.RequireAdmission();await Task.Delay(25,token);}
    var result=File.Exists(boundary.ResultPath(address))?WorkerV2Files.ReadJson<PreparationInvocationEvidence>(boundary.ResultPath(address),profile.Manifest.MaximumArtifactBytes):null;
    if(result is not null&&boundary.ActualExitSucceeded(address)&&PreparationInvocationRunner.Successful(result))await controller.ReportEndOfFileAsync(current.RunId,current.Generation,current.WorkerIdentity!,capability,token);
    else await controller.ReportFailureAsync(current.RunId,current.Generation,ControlCloseReason.Failure,"Actual normal audit child did not complete cleanly",capability,token);
   }
   state=await controller.ReadStatusAsync(capability,token);var end=state.Current!;
   monitor?.Dispose();monitor=null;
   var budget=budgets.Find(end.RunId,end.Generation)!.Owner;var joined=await budget.JoinAsync(CancellationToken.None);physicalJoined=joined;
   completed=end is{Phase:ControlPhase.Terminal,Outcome:ControlOutcome.Passed,Worker:ControlWorkerState.Joined,Evidence:ControlEvidenceState.Complete,Reconciliation:ControlReconciliation.NotRequired} && PreparationInvocationRunner.CleanTermination(budget.Snapshot(),joined);
  }
  catch(Exception error)
  {
   failure=error is CaseControlException c?c.Code:error.GetType().Name+":"+error.Message;
   try{state=await controller.ReadStatusAsync(capability);if(state.Current is{Phase:not ControlPhase.Terminal} active)await controller.ReportFailureAsync(active.RunId,active.Generation,ControlCloseReason.Failure,"Normal audit owner failed; resources retained until actual closure",capability);}catch(Exception cleanup){failure+=";Cleanup:"+cleanup.GetType().Name;}
  }
  finally
  {
   monitor?.Dispose();monitor=null;
   state=await controller.ReadStatusAsync(capability,CancellationToken.None);
   if(state.Current is{} observed && budgets.Find(observed.RunId,observed.Generation) is{} original)
    physicalJoined=await original.Owner.JoinAsync(CancellationToken.None);
   if(physicalJoined && state.Current is{Phase:ControlPhase.Terminal,Worker:ControlWorkerState.Joined,Evidence:ControlEvidenceState.Complete,Reconciliation:ControlReconciliation.NotRequired} end)
   {
    var admin=SupervisionProfile.Read(WorkerV2Files.Read(a.AdministrativeResources.Path,1048576),a.AdministrativeResources.Sha256);using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(admin.CleanupSeconds));
    try{await controller.ResetAsync(new(Guid.NewGuid(),end.RunId,end.Generation,end.Revision),capability,cleanup.Token);retired=true;}catch(Exception error){failure??="NORMAL.OWNER.RETIREMENT_FAILED:"+error.GetType().Name;}
   }
   state=await controller.ReadStatusAsync(capability,CancellationToken.None);
   WorkerV2Files.WriteImmutable(evidencePath,new{Contract="PreparationOwnerEvidence.v1",Completed=completed,Retired=retired,Failure=failure,State=state,Access=resources.AccessEvidence,ChildPackage=a.ChildPackage,OwnerPackage=a.OwnerPackage,Source=a.SourceArtifact,PhysicalMonitoring=new{watch?.LastSample,watch?.LastEstimate,watch?.SampleFailures},AdministrativeMonitoring=resources.AdministrativeMonitoringEvidence,StrategyEvaluated=false,FinancialLifecycleExecuted=false,DevelopmentStarted=false});
  }
  return completed&&retired&&failure is null?0:2;
 }
}
