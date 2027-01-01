using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayDenseIdleFinancialTests
{
    static readonly DateTimeOffset Start = new(2026,11,3,14,30,0,TimeSpan.Zero);

    [Fact]
    public async Task Dense_flat_source_skips_only_idle_callbacks_and_keeps_cache_order_and_cadence()
    {
        var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,work);
        var trace=new List<(string Owner,DateTimeOffset At)>();
        foreach(var owner in new[]{"EsDailyExecution.Exposure","EsDailyExecution.Monitor","EsDailyExecution.Refill"})
            scheduler.Schedule(owner,TimeSpan.FromMilliseconds(250),TimeSpan.FromMilliseconds(250),_=>{trace.Add((owner,clock.GetUtcNow()));return ValueTask.CompletedTask;});
        scheduler.Schedule("EsDailySnapshot.FinancialCache",TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(3),_=>{trace.Add(("Cache",clock.GetUtcNow()));return ValueTask.CompletedTask;});
        var root=barrier.BeginFrame(clock.Identity,1);long skipped=0;
        using(work.EnterRoot(root))
        {
            // Thousands of nearby source observations rather than a sparse gap.
            for(var i=1;i<=6000;i++)
            {
                var target=Start.AddMilliseconds(i).AddTicks(1);
                while(clock.NextTimerUtc is{} due&&due<target)
                {
                    var count=scheduler.CoalesceIdleFinancialHousekeepingAt(due);
                    if(count>0){skipped+=count;continue;}
                    clock.AdvanceClockTo(due);await scheduler.DispatchDueAsync(root,default);
                }
                clock.AdvanceClockTo(target);
                if(clock.NextTimerUtc<=target)await scheduler.DispatchDueAsync(root,default);
            }
        }
        Assert.Equal(2,trace.Count(x=>x.Owner=="Cache"));
        Assert.Equal(new[]{Start.AddSeconds(3),Start.AddSeconds(6)},trace.Where(x=>x.Owner=="Cache").Select(x=>x.At));
        Assert.True(skipped>0);
        foreach(var at in new[]{Start.AddSeconds(3),Start.AddSeconds(6)})
        {
            Assert.Equal(new[]{"Cache","EsDailyExecution.Exposure","EsDailyExecution.Monitor","EsDailyExecution.Refill"},trace.Where(x=>x.At==at).Select(x=>x.Owner));
            Assert.Contains(trace,x=>x.Owner=="EsDailyExecution.Exposure"&&x.At==at.AddMilliseconds(-250));
        }
        root.CompleteAfterDurableEffectsRegistered();
    }

    [Theory]
    [InlineData("material-close",false)]
    [InlineData("EsDailyExecution.Monitor",true)]
    public void Unknown_or_one_shot_callbacks_cannot_be_skipped(string owner,bool reviewedOneShot)
    {
        var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,work);
        if(!reviewedOneShot)scheduler.Schedule("EsDailyExecution.Monitor",TimeSpan.FromSeconds(1),TimeSpan.FromMilliseconds(250),_=>ValueTask.CompletedTask);
        scheduler.Schedule(owner,TimeSpan.FromSeconds(1),Timeout.InfiniteTimeSpan,_=>ValueTask.CompletedTask);
        Assert.Equal(0,scheduler.CoalesceIdleFinancialHousekeepingAt(Start.AddSeconds(1)));
        Assert.Equal(Start.AddSeconds(1),clock.NextTimerUtc);
        Assert.Equal(Start,clock.GetUtcNow());
    }
}
