using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

/// <summary>Host-owned accepted work scheduling. Recovered attempts are never advanced into new trading.</summary>
public sealed class ControlHostAttemptDriver(VersionedControlStore store,ControlStoreOwnerLease owner,CaseController controller,string capability)
{
    int stopping;
    public void RequestStop()=>Interlocked.Exchange(ref stopping,1);
    public async Task RunAsync(CancellationToken token)
    {
        while(!token.IsCancellationRequested&&Volatile.Read(ref stopping)==0)
        {
            store.RequireCurrent(owner);var current=Read();
            if(current is {Phase:ControlPhase.Accepted}&&current.OwnerEpoch==owner.Epoch&&Volatile.Read(ref stopping)==0)
            {
                try{await controller.AdvanceAsync(current.RunId,current.Generation,current.Revision,capability,token);}
                catch(CaseControlException error)when(error.Code=="CONTROL.REVISION_CONFLICT"){}
            }
            else await Task.Delay(50,token);
        }
    }
    /// <summary>Called before dropping the lease/process handles. A bounded failure is retained; it never means the child joined.</summary>
    public async Task StopOwnedAttemptAsync(CancellationToken token=default)
    {
        RequestStop();
        var stopAccepted=false;
        while(true)
        {
            token.ThrowIfCancellationRequested();store.RequireCurrent(owner);var current=Read();
            if(current is null||current.OwnerEpoch!=owner.Epoch)return;
            if(current.Phase==ControlPhase.Terminal)
            {
                if(current.Worker==ControlWorkerState.Unjoined)throw new CaseControlException(503,"CONTROL.HOST.SHUTDOWN_UNJOINED","Shutdown retained an unjoined attempt; same-attempt recovery is required.");
                return;
            }
            if(!stopAccepted)
            {
                try{await controller.StopAsync(new(Guid.NewGuid(),current.RunId,current.Generation,current.Revision),capability,token);stopAccepted=true;}
                catch(CaseControlException error)when(error.Code=="CONTROL.REVISION_CONFLICT"){continue;}
            }
            if(Read() is {Phase:not ControlPhase.Terminal})await Task.Delay(50,token);
        }
    }
    ControlAttempt? Read()=>store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
}
