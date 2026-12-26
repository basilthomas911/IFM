namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Runs the same maintenance callback immediately and periodically. Replay joins it in the owning logical frame.</summary>
public static class JoinedBusinessSchedule
{
    public static async Task RunAsync(string owner,TimeSpan period,TimeProvider clock,IReplayBusinessScheduler? replay,
        Func<CancellationToken,ValueTask> maintain,CancellationToken stoppingToken,bool immediate=true)
    {
        if(period<=TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(period));
        if(clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity&&replay is null)
            throw new InvalidOperationException("Frame-clock business maintenance requires its joined scheduler.");
        try
        {
            if(replay is not null)
            {
                if(!ReferenceEquals(replay.BusinessClock,clock))throw new InvalidOperationException("Business schedule requires the exact run clock.");
                using var registration=replay.Schedule(owner,immediate?TimeSpan.Zero:period,period,async frameToken=>
                {
                    using var joined=CancellationTokenSource.CreateLinkedTokenSource(stoppingToken,frameToken);
                    await maintain(joined.Token).ConfigureAwait(false);
                });
                await Task.Delay(Timeout.InfiniteTimeSpan,stoppingToken).ConfigureAwait(false);
                return;
            }
            using var timer=new PeriodicTimer(period,clock);
            if(!immediate&&!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))return;
            do {await maintain(stoppingToken).ConfigureAwait(false);}
            while(await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){}
    }
}
