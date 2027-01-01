using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
public interface IAuthenticatedWorkerProgressSource{Task<WorkerSupervisionProgress?> ReadAsync(ControlAttempt attempt,CancellationToken token);}
/// <summary>Private invocation/ownership authentication; observation never writes an IPC trading command.</summary>
public sealed class AuthenticatedWorkerProgressSource(IWorkerV2LaunchFactory factory,Guid controllerId,long epoch):IAuthenticatedWorkerProgressSource
{
 public async Task<WorkerSupervisionProgress?> ReadAsync(ControlAttempt attempt,CancellationToken token)
 {
  var address=new ControlAttemptAddress(attempt.RunId,attempt.Generation,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,epoch);var plan=await factory.ResolveAsync(address,token);var path=Path.Combine(plan.Invocation.ProtocolDirectory,"supervision-progress.json");if(!File.Exists(path))return null;
  var owned=await WorkerBridgeFiles.ReadAsync<WorkerV2Ownership>(plan.Invocation.WorkerOwnershipPath,token);var invocation=await WorkerBridgeFiles.ReadAsync(plan.InvocationPath,token);var worker=attempt.WorkerIdentity??throw new SupervisionException("SUPERVISION.WORKER_NOT_SELECTED");
  if(plan.Invocation.ControllerId!=controllerId||plan.Invocation.ControllerEpoch!=epoch||owned.LaunchControllerId!=controllerId||owned.LaunchControllerEpoch!=epoch||owned.RunId!=attempt.RunId||owned.Generation!=attempt.Generation||owned.WorkerToken!=worker.WorkerToken||owned.Worker.ProcessId!=worker.ProcessId||owned.Worker.ProcessStartedUtcTicks!=worker.ProcessStartedAtUtc.UtcTicks||owned.SubmittedRequestSha256!=attempt.SubmittedRequestSha256||owned.ResolvedCaseSha256!=attempt.ResolvedCaseSha256||owned.WorkerAssemblySha256!=plan.Assembly.Sha256||owned.InvocationSha256!=WorkerBridgeFiles.Hash(invocation)||owned.GenerationMetadataSha256!=plan.Invocation.GenerationMetadata.Sha256||owned.TargetManifestSha256!=plan.Invocation.TargetManifest.Sha256||worker.ResourceOwnerSha256!=WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(owned,WorkerBridgeFiles.Json)))throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_OWNERSHIP");
  WorkerBridgeFiles.RequireNoLinks(path);
  // The child atomically replaces this diagnostic; never deny its delete-sharing.
  await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.Asynchronous);if(file.Length is <2 or >1048576)throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_BOUND");var bytes=new byte[checked((int)file.Length)];await file.ReadExactlyAsync(bytes,token);
  var value=StrictControlJson.Parse(bytes).Deserialize<WorkerSupervisionProgress>(WorkerV2Files.Json)??throw new SupervisionException("SUPERVISION.WORKER_PROGRESS_INVALID");WorkerProgressGate.RequireSubject(value,attempt,epoch);return value;
 }
}

/// <summary>Physical failures close durable admission; cancellation never substitutes for final-cut or actual-join receipts.</summary>
public sealed class ControlSupervisionMonitor(VersionedControlStore store,ControlStoreOwnerLease lease,CaseController controller,PersistedControlSupervision supervision,IAuthenticatedWorkerProgressSource progress,string capability)
{
 WorkerProgressGate? gate;Guid selected;
 public async Task RunAsync(CancellationToken token){while(!token.IsCancellationRequested){await SweepAsync(token);await Task.Delay(100,token);}}
 public async Task SweepAsync(CancellationToken token=default)
 {
  store.RequireCurrent(lease);supervision.RetainFailures();var current=Read();if(current is null||current.Phase is ControlPhase.Finalizing or ControlPhase.Terminal||current.OwnerEpoch!=lease.Epoch)return;
  var budget=supervision.Find(current.RunId,current.Generation)??throw new SupervisionException("SUPERVISION.ACCEPTED_BUDGET_MISSING");budget.Owner.Check();var failure=budget.Snapshot().Failure;
  if(failure is null&&current.Phase==ControlPhase.Running&&current.WorkerIdentity is not null)
  {
   try{var observed=await budget.Owner.RunIoAsync(ct=>progress.ReadAsync(current,ct),token);if(observed is not null){if(selected!=current.RunId){selected=current.RunId;gate=new();}if(gate!.Observe(observed,current,lease.Epoch))budget.Owner.ObserveProgress("AuthenticatedWorkerFrameCut",observed.Revision);}}
   catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
   catch(Exception error)when(error is IOException or InvalidOperationException or JsonException or UnauthorizedAccessException or OperationCanceledException){budget.Owner.FailResource(error is SupervisionException known?known.Code:"SUPERVISION.WORKER_PROGRESS_UNAVAILABLE");}
   failure=budget.Snapshot().Failure;
  }
  if(failure is null)return;var latest=Read();if(latest?.RunId!=current.RunId||latest.Generation!=current.Generation||latest.Phase is ControlPhase.Finalizing or ControlPhase.Terminal)return;
  var reason=failure.Code.Contains("NO_PROGRESS",StringComparison.Ordinal)?ControlCloseReason.NoProgressTimeout:failure.Code.Contains("OVERALL",StringComparison.Ordinal)?ControlCloseReason.OverallTimeout:failure.Code.Contains("PHASE",StringComparison.Ordinal)?ControlCloseReason.PhaseTimeout:ControlCloseReason.Failure;
  await controller.ReportFailureAsync(current.RunId,current.Generation,reason,failure.Code,capability,CancellationToken.None);budget.Retain();
 }
 ControlAttempt? Read()=>store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
}
