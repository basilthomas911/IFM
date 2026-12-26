using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayAdaptiveMaintenanceTests
{
    [Fact]
    public async Task Delayed_periodic_import_preserves_its_first_due_time()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);using var stop=new CancellationTokenSource();var calls=0;
        var running=BusinessServiceSchedule.RunAsync("delayed-import",TimeSpan.FromMinutes(1),clock,scheduler,token=>
            {Assert.NotNull(clock.ReplayFrameId);calls++;return ValueTask.CompletedTask;},stop.Token,immediate:false);
        try
        {
            for(var sequence=1;sequence<=2;sequence++)
            {
                var frame=barrier.BeginFrame(clock.Identity,sequence);
                using(registry.EnterRoot(frame))await scheduler.DispatchDueAsync(frame,default);
                frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
                Assert.Equal(sequence-1,calls);clock.AdvanceClockTo(clock.GetUtcNow().AddMinutes(1));
            }
        }
        finally{stop.Cancel();await running;}
        Assert.Empty(scheduler.RegisteredOwners);
    }
    [Fact]
    public async Task Callback_selected_delays_reschedule_exactly_and_callbacks_keep_the_current_frame()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);using var stop=new CancellationTokenSource();
        var frames=new List<Guid?>();
        var service=BusinessServiceSchedule.RunAdaptiveAsync("adaptive-reference",clock,scheduler,token=>
        {frames.Add(clock.ReplayFrameId);return ValueTask.FromResult(frames.Count==1?TimeSpan.FromSeconds(10):TimeSpan.FromSeconds(30));},stop.Token);
        async Task Dispatch(long sequence)
        {
            var frame=barrier.BeginFrame(clock.Identity,sequence);
            using(registry.EnterRoot(frame))await scheduler.DispatchDueAsync(frame,default);
            frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        }
        try
        {
            Assert.Empty(frames);await Dispatch(1);Assert.Single(frames);
            clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(9));await Dispatch(2);Assert.Single(frames);
            clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(1));await Dispatch(3);Assert.Equal(2,frames.Count);
            clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(29));await Dispatch(4);Assert.Equal(2,frames.Count);
            clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(1));await Dispatch(5);Assert.Equal(3,frames.Count);
            Assert.All(frames,frame=>Assert.NotNull(frame));Assert.Equal(3,frames.Distinct().Count());
        }
        finally{stop.Cancel();await service;}
        Assert.Empty(scheduler.RegisteredOwners);
    }
}
