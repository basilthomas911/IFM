using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayStartupSchedulerPumpTests
{
    [Fact]
    public async Task Immediate_callbacks_join_same_frame_to_stability_without_advancing_or_dispatching_future_work()
    {
        var cut=DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");
        var clock=new ReplayTimeProvider(cut,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);
        var future=false;var joined=false;IDisposable? nested=null;
        using var first=scheduler.Schedule("normal-warmup",TimeSpan.Zero,Timeout.InfiniteTimeSpan,async token=>
        {
            Assert.NotNull(clock.ReplayFrameId);await Task.Yield();joined=true;
            nested=scheduler.Schedule("normal-followup",TimeSpan.Zero,Timeout.InfiniteTimeSpan,token=>ValueTask.CompletedTask);
        });
        using var later=scheduler.Schedule("future-maintenance",TimeSpan.FromSeconds(1),Timeout.InfiniteTimeSpan,token=>
            {future=true;return ValueTask.CompletedTask;});
        var frame=barrier.BeginFrame(clock.Identity,1);
        using(registry.EnterRoot(frame))
        {
            var result=await ReplayStartupSchedulerPump.DispatchAsync(scheduler,clock,frame,Substitute.For<IEmulatorLedgerStore>(),default);
            Assert.True(joined);Assert.False(future);Assert.Equal(cut,clock.GetUtcNow());
            Assert.Equal(new[]{"normal-warmup","normal-followup"},result.CompletedOwners);Assert.Equal(0,result.MarketFramesAdmitted);
            Assert.Empty((await ReplayStartupSchedulerPump.DispatchAsync(scheduler,clock,frame,Substitute.For<IEmulatorLedgerStore>(),default)).CompletedOwners);
        }
        frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        Assert.Equal(0,barrier.OutstandingCount);nested?.Dispose();
    }
}
