using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.HostedServices;

/// <summary>Compatibility facade for the common joined business scheduler.</summary>
public static class BusinessServiceSchedule
{
    /// <summary>Preserves callback-selected business delays without leaving an asynchronous clock wait outside its replay frame.</summary>
    public static async Task RunAdaptiveAsync(string owner, TimeProvider clock,IReplayBusinessScheduler? replay,
        Func<CancellationToken,ValueTask<TimeSpan>> maintain,CancellationToken stoppingToken)
    {
        if(clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity&&replay is null)
            throw new InvalidOperationException("Adaptive business maintenance requires its joined scheduler.");
        if(replay is null)
        {
            try{while(!stoppingToken.IsCancellationRequested){var delay=await maintain(stoppingToken).ConfigureAwait(false);RequireDelay(delay);await Task.Delay(delay,clock,stoppingToken).ConfigureAwait(false);}}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){}
            return;
        }
        if(!ReferenceEquals(replay.BusinessClock,clock))throw new InvalidOperationException("Exact business clock required.");
        var gate=new object();IDisposable? registration=null;bool retired=false;
        async ValueTask Execute(CancellationToken token)
        {
            using var joined=CancellationTokenSource.CreateLinkedTokenSource(token,stoppingToken);
            var delay=await maintain(joined.Token).ConfigureAwait(false);RequireDelay(delay);
            lock(gate){if(retired||stoppingToken.IsCancellationRequested)return;registration!.Dispose();registration=replay.Schedule(owner,delay,Timeout.InfiniteTimeSpan,Execute);}
        }
        try
        {
            lock(gate)registration=replay.Schedule(owner,TimeSpan.Zero,Timeout.InfiniteTimeSpan,Execute);
            await Task.Delay(Timeout.InfiniteTimeSpan,stoppingToken).ConfigureAwait(false);
        }
        catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){}
        finally{lock(gate){retired=true;registration?.Dispose();}}
    }
    static void RequireDelay(TimeSpan delay){if(delay<=TimeSpan.Zero)throw new InvalidOperationException("Positive adaptive business delay required.");}
    public static Task RunAsync(string owner,TimeSpan period,TimeProvider clock,IReplayBusinessScheduler? replay,
        Func<CancellationToken,ValueTask> maintain,CancellationToken stoppingToken,bool immediate=true)
        => TomasAI.IFM.Shared.EventModelActor.Contracts.JoinedBusinessSchedule.RunAsync(owner,period,clock,replay,maintain,stoppingToken,immediate);
}
