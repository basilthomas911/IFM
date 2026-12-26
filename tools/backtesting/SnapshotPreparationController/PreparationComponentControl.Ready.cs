using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
public sealed partial class PreparationComponentControl
{
 public async Task MetadataActorsReadyAndAwaitRunningAsync(CancellationToken token)
 {
  fence.RequireLaunch(control.ControllerEpoch,control.ControllerId);Stop.ThrowIfCancellationRequested();
  using var process=Process.GetCurrentProcess();var image=process.MainModule?.FileName??throw new InvalidOperationException("NORMAL.CONTROL.IMAGE_REQUIRED");
  WorkerV2Files.WriteImmutable(At("preparation-ready.json"),new PreparationComponentReady(1,"PreparationComponentReady.v1",control.Subject.RunId,control.Subject.Generation,control.WorkerToken,control.ControllerId,control.ControllerEpoch,process.Id,process.StartTime.ToUniversalTime().Ticks,image,WorkerV2Files.Hash(WorkerV2Files.Read(image,16777216)),true,false));
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,Stop);
  while(true)
  {
   var state=fence.Require(control.ControllerEpoch,control.ControllerId);var phase=state["Current"]?["Phase"]?.GetValue<string>();
   if(phase=="Running"){RequireRunning();return;}
   if(phase!="Launching")throw new InvalidOperationException("NORMAL.CONTROL.NOT_LAUNCHING_OR_RUNNING");
   await Task.Delay(TimeSpan.FromMilliseconds(25),owner.PhysicalTime,linked.Token);
  }
 }
}
