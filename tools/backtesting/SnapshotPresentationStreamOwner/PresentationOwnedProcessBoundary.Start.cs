using Ifm.SnapshotNormalQualification;
using System.Diagnostics;
using System.Text;
using Ifm.Sp17ProcessIdentity;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationOwnedProcessBoundary
{
 public async Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress at,CancellationToken token)
 {
  Fence(at,"Start");var child=Require(at);await serial.WaitAsync(token);
  try
  {
   Fence(at,"Start");if(child.Invocation is null||child.Process is not null||File.Exists(Path.Combine(child.Protocol,"audit-ready.json")))throw new InvalidDataException("NORMAL.OWNER.START_ALREADY_ISSUED");
   var manifest=WorkerV2Files.ReadJson<SnapshotConsumedPackageManifest>(admission.ChildPackage.Path,16777216);var image=Path.ChangeExtension(manifest.EntryAssembly.Path,".exe");var executable=manifest.Files.Single(p=>p.Path==image);WorkerV2Files.Verify(executable);
   var start=new ProcessStartInfo(image){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(image)!};
   start.ArgumentList.Add("--execute");start.ArgumentList.Add(child.Invocation!.Path);start.ArgumentList.Add(child.Invocation!.Sha256);start.ArgumentList.Add(child.Evidence);
   var temporary=WorkerProcessEnvironment.Configure(start,child.Plan.Validate().MutableDirectory);Directory.CreateDirectory(temporary);
   foreach(var pair in resources.ChildCredentials(at,admission.NormalEnvironment))start.Environment[pair.Key]=pair.Value;
   Fence(at,"Start");child.Process=Process.Start(start)??throw new IOException("NORMAL.OWNER.CHILD_CREATE_FAILED");
   var owner=budgets.Find(at.RunId,at.Generation)!.Owner;var kernel=PresentationProcessIdentityCapture.Capture(child.Process,executable.Path,executable.Sha256,Math.Min(5000,owner.Profile.IoSeconds*1000),token);child.Actual=new(kernel.ProcessId,kernel.StartedUtcTicks,kernel.Image,kernel.ImageSha256);WorkerV2Files.WriteImmutable(Path.Combine(child.Protocol,"query-child-kernel-identity.json"),kernel);
   child.Stdout=PresentationConsoleCapture.DrainAsync(child.Process.StandardOutput,Path.Combine(child.Protocol,"stdout.log"),owner,child.LogStop.Token);child.Stderr=PresentationConsoleCapture.DrainAsync(child.Process.StandardError,Path.Combine(child.Protocol,"stderr.log"),owner,child.LogStop.Token);owner.TrackEstablishedEffect(child.Stdout);owner.TrackEstablishedEffect(child.Stderr);
   child.Identity=new(child.Token,child.Actual.ProcessId,new DateTimeOffset(child.Actual.ProcessStartedUtcTicks,TimeSpan.Zero),child.Invocation!.Sha256,"CaseWorkerEpochFence.v2");
   WorkerV2Files.WriteImmutable(Path.Combine(child.Protocol,"actual-launch.json"),child.Actual);
  }
  finally{serial.Release();}
  var readyPath=Path.Combine(child.Protocol,"audit-ready.json");
  while(!File.Exists(readyPath)){Fence(at,"Start");if(child.Process.HasExited)throw new InvalidOperationException("NORMAL.OWNER.CHILD_EXITED_BEFORE_AUDIT_READY");await Task.Delay(25,token);}
  var ready=WorkerV2Files.ReadJson<NormalAuditComponentReady>(readyPath,65536);var actual=child.Actual!;
  if(ready.Contract!="NormalPresentationComponentReady.v1"||ready.Version!=1||ready.RunId!=at.RunId||ready.Generation!=at.Generation||ready.ControllerId!=lease.ControllerId||ready.ControllerEpoch!=lease.Epoch||ready.WorkerToken!=child.Token||ready.ProcessId!=actual.ProcessId||ready.StartedUtcTicks!=actual.ProcessStartedUtcTicks||ready.ImagePath!=actual.ExecutablePath||ready.ImageSha256!=actual.ExecutableSha256||!ready.ActualNormalQueryActorStarted||ready.StrategyEvaluationPermitted||!WorkerV2Files.AuthenticateProcess(actual))throw new InvalidDataException("NORMAL.OWNER.ACTUAL_AUDIT_READINESS_IDENTITY");
  Fence(at,"Start");return child.Identity=new(child.Token,actual.ProcessId,new DateTimeOffset(actual.ProcessStartedUtcTicks,TimeSpan.Zero),child.Invocation!.Sha256,"CaseWorkerEpochFence.v2");
 }
 public IReadOnlyList<WorkerProcessIdentity> ObservedChildren()=>children.Values.Where(c=>c.Actual is not null).Select(c=>c.Actual!).ToArray();
 public bool HasExited(ControlAttemptAddress at)=>Require(at).Process?.HasExited??false;
 public bool ActualExitSucceeded(ControlAttemptAddress at)=>Require(at).Process is{HasExited:true,ExitCode:0};
 public string ResultPath(ControlAttemptAddress at)=>Require(at).Evidence;public Task<bool> RestoreWhenActualPartialObservedAsync(ControlAttemptAddress at,CancellationToken token)=>resources.RestoreWhenActualPartialObservedAsync(at,Require(at).Protocol,token);
}
