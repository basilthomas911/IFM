using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotObservedProcessExit(int Version,string Contract,Guid RunId,long Generation,Guid WorkerToken,string InvocationSha256,string ProfileSha256,string PackageSha256,WorkerProcessIdentity Worker,Guid ObservingControllerId,long ObservingControllerEpoch,WorkerProcessIdentity Observer,int ExitCode,DateTimeOffset ObservedAtUtc,string EvidenceKind);
/// <summary>Controller-owned OS observations only; worker completion JSON is never process-exit evidence.</summary>
public static class SnapshotProcessExitEvidence
{
 public const string Contract="SnapshotObservedProcessExit.v1";
 public static string PathFor(SnapshotWorkerInvocation input){var control=Path.GetFullPath(input.Subject.ControlNamespace);var mutable=Path.GetFullPath(input.MutableDirectory).TrimEnd(Path.DirectorySeparatorChar);if(control.Equals(mutable,StringComparison.OrdinalIgnoreCase)||control.StartsWith(mutable+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SNAPSHOT.EXIT.WORKER_OWNED_RECEIPT_ROOT_FORBIDDEN");return WorkerV2Files.Within(control,Path.Combine(control,"snapshot-process-exits",$"{input.Subject.RunId:N}-{input.Subject.Generation}-{input.WorkerToken:N}.json"));}
 public static async Task<WorkerProcessIdentity> AuthenticateStartedAsync(Process process,string expectedPath,string expectedSha256,TimeSpan timeout,Action requireOwner,CancellationToken token=default)
 {
  if(timeout<=TimeSpan.Zero||timeout>TimeSpan.FromMinutes(2))throw new ArgumentOutOfRangeException(nameof(timeout));var start=Stopwatch.GetTimestamp();
  while(true){token.ThrowIfCancellationRequested();requireOwner();try{var identity=WorkerV2Files.Inspect(process);if(!Path.GetFullPath(identity.ExecutablePath).Equals(Path.GetFullPath(expectedPath),StringComparison.OrdinalIgnoreCase)||identity.ExecutableSha256!=expectedSha256)throw new InvalidDataException("SNAPSHOT.EXIT.STARTED_IMAGE_MISMATCH");return identity;}catch(InvalidDataException error)when(error.Message=="WORKER.V2.PROCESS_IMAGE_MISSING"&&!process.HasExited&&Stopwatch.GetElapsedTime(start)<timeout){await Task.Delay(5,token);}}
 }
 public static SnapshotObservedProcessExit Observe(Process retained,WorkerProcessIdentity authenticated,SnapshotWorkerInvocation input,string invocationHash,Guid controllerId,long controllerEpoch)
 {
  if(controllerId==Guid.Empty||controllerEpoch<input.ControllerEpoch||retained.Id!=authenticated.ProcessId||retained.StartTime.ToUniversalTime().Ticks!=authenticated.ProcessStartedUtcTicks||!retained.HasExited)throw new InvalidDataException("SNAPSHOT.EXIT.RETAINED_PROCESS_NOT_AUTHENTICATED_OR_EXITED");
  var code=retained.ExitCode;return new(1,Contract,input.Subject.RunId,input.Subject.Generation,input.WorkerToken,invocationHash,input.ProfileManifest.Sha256,input.Package.Sha256,authenticated,controllerId,controllerEpoch,WorkerV2Files.CurrentProcess(),code,DateTimeOffset.UtcNow,"AuthenticatedRetainedOsProcessHandle");
 }
 public static void Persist(SnapshotWorkerInvocation input,SnapshotObservedProcessExit observation)=>WorkerV2Files.WriteImmutable(PathFor(input),observation);
 public static SnapshotObservedProcessExit? Read(SnapshotWorkerInvocation input,WorkerProcessIdentity expectedWorker,string invocationHash)
 {
  var path=PathFor(input);if(!File.Exists(path))return null;var value=WorkerV2Files.ReadJson<SnapshotObservedProcessExit>(path,65536);
  if(value.Version!=1||value.Contract!=Contract||value.RunId!=input.Subject.RunId||value.Generation!=input.Subject.Generation||value.WorkerToken!=input.WorkerToken||value.InvocationSha256!=invocationHash||value.ProfileSha256!=input.ProfileManifest.Sha256||value.PackageSha256!=input.Package.Sha256||value.Worker!=expectedWorker||value.ObservingControllerId==Guid.Empty||value.ObservingControllerEpoch<input.ControllerEpoch||value.Observer.ProcessId<=0||value.Observer.ProcessStartedUtcTicks<=0||value.EvidenceKind!="AuthenticatedRetainedOsProcessHandle")throw new InvalidDataException("SNAPSHOT.EXIT.CONTROLLER_RECEIPT_SUBJECT_MISMATCH");return value;
 }
 public static bool Successful(SnapshotObservedProcessExit? value)=>value is{Version:1,Contract:SnapshotProcessExitEvidence.Contract,EvidenceKind:"AuthenticatedRetainedOsProcessHandle",ExitCode:0};
}