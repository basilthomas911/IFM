using Ifm.SnapshotNormalQualification;
using System.Text.Json;
using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationOwnedProcessBoundary
{
 Child DiscoverExisting(ControlAttemptAddress at)
 {
  if(children.TryGetValue((at.RunId,at.Generation),out var existing))return existing;
  var plan=resources.AdoptExisting(at);var directory=Path.Combine(plan.Validate().MutableDirectory,"presentation-query-protocol");var invocationPath=Path.Combine(directory,"invocation.json");var invocation=WorkerV2Files.ReadJson<NormalAuditInvocationManifest>(invocationPath,1048576);
  if(invocation.ComponentProfile.Sha256!=admission.ComponentProfile.Sha256||invocation.ConsumedPackage.Sha256!=admission.ChildPackage.Sha256||invocation.CommittedSources.Sha256!=admission.SourceArtifact.Sha256||invocation.Control is null)throw new InvalidDataException("NORMAL.OWNER.EXISTING_INVOCATION_CHANGED");
  WorkerV2Files.Verify(invocation.Control);var control=WorkerV2Files.ReadJson<NormalAuditControlManifest>(invocation.Control.Path,65536);
  if(control.Subject.RunId!=at.RunId||control.Subject.Generation!=at.Generation||control.Subject.SubmittedRequestSha256!=at.SubmittedRequestSha256||control.Subject.ResolvedCaseSha256!=at.ResolvedCaseSha256||control.ProtocolRoot!=directory)throw new InvalidDataException("NORMAL.OWNER.EXISTING_SUBJECT_CHANGED");
  var child=new Child(plan,control.WorkerToken,directory,Pin(invocationPath));var launch=Path.Combine(directory,"actual-launch.json");
  if(File.Exists(launch))child.Actual=WorkerV2Files.ReadJson<WorkerProcessIdentity>(launch,65536);
  else
  {
   var early=WorkerV2Files.ReadJson<System.Text.Json.Nodes.JsonObject>(Path.Combine(directory,"child-ownership.json"),65536);
   if(early["Contract"]?.GetValue<string>()!="NormalPresentationEarlyOwnership.v1"||early["WorkerToken"]?.GetValue<Guid>()!=child.Token)throw new InvalidDataException("NORMAL.OWNER.EARLY_OWNERSHIP_REQUIRED");
   child.Actual=early["Actual"]!.Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!;
  }
  var package=WorkerV2Files.ReadJson<TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackageManifest>(admission.ChildPackage.Path,16777216);var image=Path.ChangeExtension(package.EntryAssembly.Path,".exe");var pin=package.Files.Single(p=>p.Path==image);
  if(child.Actual.ExecutablePath!=image||child.Actual.ExecutableSha256!=pin.Sha256)throw new InvalidDataException("NORMAL.OWNER.EXISTING_IMAGE_CHANGED");
  child.Identity=new(child.Token,child.Actual.ProcessId,new(child.Actual.ProcessStartedUtcTicks,TimeSpan.Zero),child.Invocation.Sha256,"CaseWorkerEpochFence.v2");
  try{child.Process=Process.GetProcessById(child.Actual.ProcessId);if(!child.Process.HasExited&&!WorkerV2Files.AuthenticateProcess(child.Actual))throw new InvalidDataException("NORMAL.OWNER.EXISTING_PROCESS_NOT_AUTHENTICATED");}catch(ArgumentException){child.Process=null;}
  if(!children.TryAdd((at.RunId,at.Generation),child))throw new InvalidDataException("NORMAL.OWNER.DUPLICATE_CHILD");return child;
 }
}
