using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHost;
public sealed class ReplayWorkerCommandChannel:IDisposable {
 readonly WorkerV2Kernel kernel;
 public ReplayWorkerCommandChannel(BacktestingWorkerInvocation invocation){kernel=(WorkerV2Kernel)(WorkerEpochProtocolScope.Current??throw new InvalidOperationException("WORKER.V2.KERNEL_REQUIRED"));}
 public CancellationToken StartupCancellation=>kernel.StartupCancellation;
 public CancellationToken StopAdmission=>kernel.StopAdmission;
 public bool IsReplayRequested=>kernel.BusinessAdmissionEstablished;
 public void MarkReady(string? evidenceSha=null){var access=CaseAccessComposition.RequireProcessOwner(kernel.Invocation);WorkerV2Files.WriteImmutable(kernel.FileAt("environment-access-readiness-check.json"),access.Session.Snapshot());access.Session.RequireNoViolations();kernel.MarkReady(evidenceSha);}
 public Task<Guid> WaitForReplayAsync(CancellationToken token=default)=>kernel.WaitForReplayAsync(token);
 public Task RequestStopAsync(){kernel.Seal("NORMAL_CHANNEL_STOP");return Task.CompletedTask;}
 public void Dispose(){}
}
