using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

/// <summary>Private backend observation; no HTTP route accepts a completion or financial assertion.</summary>
public static class NormalWorkerCompletionObserver
{
    public static async Task RunAsync(VersionedControlStore store,ControlStoreOwnerLease owner,CaseController controller,
        ProcessCaseControlWorkerBoundary worker,string internalCapability,CancellationToken token,IControlSupervision? supervision=null)
    {
        while(!token.IsCancellationRequested)
        {
            await Task.Delay(100,token);store.RequireCurrent(owner);
            var current=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
            if(current is not {Phase:ControlPhase.Running,WorkerIdentity:not null}||current.OwnerEpoch!=owner.Epoch)continue;
            var address=new ControlAttemptAddress(current.RunId,current.Generation,current.SubmittedRequestSha256,current.ResolvedCaseSha256,owner.Epoch);
            try
            {
                var budget=supervision?.Find(current.RunId,current.Generation);if(budget?.Snapshot().Failure is not null)continue;
                var reply=budget is null?await worker.ReadNormalCompletionIfPresentAsync(address,token):await budget.Owner.RunIoAsync(ct=>worker.ReadNormalCompletionIfPresentAsync(address,ct),token);
                if(reply is null)continue;
                if(reply.Status=="Completed"&&reply.Code=="WORKER.V2.NORMAL_COMPLETED")
                    await controller.ReportEndOfFileAsync(current.RunId,current.Generation,current.WorkerIdentity,internalCapability,token);
                else if(reply.Status=="Failed"&&reply.Code=="WORKER.V2.NORMAL_FAILED")
                    await controller.ReportFailureAsync(current.RunId,current.Generation,ControlCloseReason.Failure,"WORKER.V2.NORMAL_FAILED",internalCapability,token);
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){break;}
            catch(Exception error)when(error is IOException or InvalidOperationException or System.Text.Json.JsonException or UnauthorizedAccessException or OperationCanceledException)
            {
                store.RequireCurrent(owner);
                var selected=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
                // A concurrent Stop owns its own finalization; an observation may not convert it into failure.
                if(selected is {Phase:ControlPhase.Running}&&selected.RunId==current.RunId&&selected.Generation==current.Generation)
                    await controller.ReportFailureAsync(current.RunId,current.Generation,ControlCloseReason.Failure,"WORKER.V2.OBSERVATION_UNAVAILABLE",internalCapability,token);
            }
        }
    }
}
