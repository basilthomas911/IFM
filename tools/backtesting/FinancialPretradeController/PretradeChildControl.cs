using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeController;
/// <summary>Readiness handshake for a real nontrading child under the actual controller launch transition.</summary>
public sealed class PretradeChildControl:IAsyncDisposable
{
 readonly PretradeControlManifest c;readonly WorkerReadOnlyControllerFence fence;readonly AttemptSupervisor owner;readonly ITimer timer;readonly CancellationTokenSource stop=new();Exception? failure;readonly string mutable;long lastCompletedFrame;ulong lastAck;long lastRaw,lastPublished;
 public CancellationToken Stop=>stop.Token;
 public PretradeChildControl(WorkerPinnedFile pin,AttemptSupervisor owner,string mutableRoot)
 {WorkerV2Files.Verify(pin);c=WorkerV2Files.ReadJson<PretradeControlManifest>(pin.Path,65536);this.owner=owner;mutable=mutableRoot;if(c.Version!=1||c.Contract!="FinancialPretradeControl.v1"||c.Subject.RunId!=owner.Identity.RunId||c.Subject.Generation!=owner.Identity.Generation||c.Subject.StartOperationId!=owner.Identity.StartOperationId||c.Subject.SubmittedRequestSha256!=owner.Identity.SubmittedRequestSha256||c.WorkerToken==Guid.Empty||!WorkerV2Files.AuthenticateProcess(c.ControllerProcess))throw new InvalidDataException("PRETRADE.ORIGINAL_CONTROLLER_REQUIRED");WorkerV2Files.Within(mutableRoot,c.ProtocolRoot);fence=new(c.Subject);fence.RequireLaunch(c.ControllerEpoch,c.ControllerId);timer=owner.PhysicalTime.CreateTimer(_=>Poll(),null,TimeSpan.Zero,TimeSpan.FromMilliseconds(25));}
 public void ReportCompletedSourceFrame(Guid frame,WorkerV2FinalCut cut,WorkerPinnedFile actualCompletion)
 {
  RequireRunning();var value=new PretradeSourceProgress(1,new(1,c.Subject.RunId,c.Subject.Generation,c.WorkerToken,c.ControllerEpoch,cut.FrameSequence,owner.Snapshot().Phase,cut),frame,WorkerV2Files.CurrentProcess(),actualCompletion,true);
  PretradeSourceProgressRules.Require(value,c.Subject.RunId,c.Subject.Generation,c.WorkerToken,c.ControllerEpoch,value.Actual,mutable);
  if(cut.FrameSequence<=lastCompletedFrame||cut.NativeAcknowledgedSequence<=lastAck||cut.LastSourceOrdinal<=lastRaw)throw new InvalidDataException("PRETRADE.PROGRESS.SOURCE_REGRESSION_OR_DUPLICATE");
  owner.ObserveProgress("PreparedNativeInputAcknowledged",cut.FrameSequence);lastCompletedFrame=cut.FrameSequence;lastAck=cut.NativeAcknowledgedSequence;lastRaw=cut.LastSourceOrdinal;
  var now=System.Diagnostics.Stopwatch.GetTimestamp();if(lastPublished!=0&&System.Diagnostics.Stopwatch.GetElapsedTime(lastPublished,now)<TimeSpan.FromSeconds(1))return;
  PretradeProgressPublication.Publish(c.ProtocolRoot,value);lastPublished=now;
 }
 string At(string name)=>WorkerV2Files.Within(c.ProtocolRoot,Path.Combine(c.ProtocolRoot,name));
 void Poll(){try{if(!WorkerV2Files.IsAlive(c.ControllerProcess))throw new InvalidOperationException("PRETRADE.PARENT_EXITED");fence.Require(c.ControllerEpoch,c.ControllerId);if(File.Exists(At("seal.json")))stop.Cancel();}catch(Exception e){Interlocked.CompareExchange(ref failure,e,null);stop.Cancel();}}
 public void RequireRunning(){if(failure is{} e)throw new InvalidOperationException("PRETRADE.FENCED",e);stop.Token.ThrowIfCancellationRequested();owner.RequireAdmission();fence.Require(c.ControllerEpoch,c.ControllerId,true);}
 public async Task PublishPreparedAndAwaitRunningAsync(WorkerPinnedFile actualStartupObservation,CancellationToken token)
 {WorkerV2Files.Within(c.ProtocolRoot,actualStartupObservation.Path);WorkerV2Files.Verify(actualStartupObservation);fence.RequireLaunch(c.ControllerEpoch,c.ControllerId);var actual=WorkerV2Files.CurrentProcess();WorkerV2Files.WriteImmutable(At("pretrade-ready.json"),new PretradeChildReady(1,"FinancialPretradeReady.v1",c.Subject.RunId,c.Subject.Generation,c.WorkerToken,c.ControllerId,c.ControllerEpoch,actual,actualStartupObservation));using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,Stop);while(true){var state=fence.Require(c.ControllerEpoch,c.ControllerId);var phase=state["Current"]?["Phase"]?.GetValue<string>();if(phase=="Running"){RequireRunning();return;}if(phase!="Launching")throw new InvalidOperationException("PRETRADE.NOT_LAUNCHING_OR_RUNNING");await Task.Delay(25,linked.Token);}}
 public async ValueTask DisposeAsync(){await timer.DisposeAsync();stop.Dispose();}
}
