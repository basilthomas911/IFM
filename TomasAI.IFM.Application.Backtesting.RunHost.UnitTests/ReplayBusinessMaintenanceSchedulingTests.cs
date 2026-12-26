using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using NSubstitute;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayBusinessMaintenanceSchedulingTests
{
    [Fact]
    public async Task Ordinary_ema_service_registers_all_three_horizons_and_awaits_their_real_preparation_callbacks()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);
        var market=NSubstitute.Substitute.For<TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi>();
        var frames=new List<Guid?>();
        market.PrepareSessionAsync(NSubstitute.Arg.Any<DateOnly>(),NSubstitute.Arg.Any<CancellationToken>()).Returns(_=>
        {
            frames.Add(clock.ReplayFrameId);
            return Task.FromResult(Array.Empty<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel>());
        });
        var ready=new TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.ActorRuntimeStartupSignal();ready.Complete();
        using var service=new EmaRegimeWarmupService(NSubstitute.Substitute.For<TomasAI.IFM.Application.Storage.IDbContextFactory>(),market,
            NSubstitute.Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IActorService>(),new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar(),clock,
            new(){CalculationPolicy=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.EmaStackRegimePolicy.Version},
            Microsoft.Extensions.Logging.Abstractions.NullLogger<EmaRegimeWarmupService>.Instance,ready,replayScheduler:scheduler);
        await service.StartAsync(default);
        try
        {
            await scheduler.WaitForOwnersAsync(["EmaRegimeWarmupService/Daily","EmaRegimeWarmupService/Weekly","EmaRegimeWarmupService/Monthly"],TimeSpan.FromSeconds(3),default);
            var frame=barrier.BeginFrame(clock.Identity,1);
            using(registry.EnterRoot(frame))await scheduler.DispatchDueAsync(frame,default);
            frame.CompleteAfterDurableEffectsRegistered();Assert.Equal(3,frames.Count);Assert.All(frames,id=>Assert.Equal(frame.FrameId,id));
        }
        finally {await service.StopAsync(default);}
        Assert.Empty(scheduler.RegisteredOwners);
    }
    [Fact]
    public async Task Maintenance_is_joined_to_the_current_frame_and_unregisters_on_service_stop()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);using var stop=new CancellationTokenSource();
        var entered=new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;
        var service=BusinessServiceSchedule.RunAsync("controlled-maintenance",TimeSpan.FromSeconds(5),clock,scheduler,async token=>
            {calls++;entered.TrySetResult(clock.ReplayFrameId!.Value);await release.Task.WaitAsync(token);},stop.Token);
        try
        {
            Assert.Equal(0,calls);var frame=barrier.BeginFrame(clock.Identity,1);
            using(registry.EnterRoot(frame))
            {
                var pending=scheduler.DispatchDueAsync(frame,default).AsTask();
                Assert.Equal(frame.FrameId,await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)));Assert.False(pending.IsCompleted);
                release.SetResult();await pending;
            }
            frame.CompleteAfterDurableEffectsRegistered();clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(5));
            var next=barrier.BeginFrame(clock.Identity,2);using(registry.EnterRoot(next))await scheduler.DispatchDueAsync(next,default);
            next.CompleteAfterDurableEffectsRegistered();Assert.Equal(2,calls);Assert.Equal(0,barrier.OutstandingCount);
        }
        finally{release.TrySetResult();stop.Cancel();await service;}
        Assert.Empty(scheduler.RegisteredOwners);
    }
    sealed class OrdinaryClock(ReplayTimeProvider inner):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>inner.GetUtcNow();
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)=>inner.CreateTimer(callback,state,dueTime,period);
    }
    [Fact]
    public async Task Ordinary_mode_preserves_immediate_first_maintenance_and_periodic_cadence()
    {
        var source=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        using var stop=new CancellationTokenSource();var calls=0;var second=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service=BusinessServiceSchedule.RunAsync("ordinary-maintenance",TimeSpan.FromSeconds(5),new OrdinaryClock(source),null,
            _=>{if(Interlocked.Increment(ref calls)==2)second.SetResult();return ValueTask.CompletedTask;},stop.Token);
        try {Assert.Equal(1,calls);source.AdvanceClockTo(source.GetUtcNow().AddSeconds(5));source.DispatchDueTimers();await second.Task.WaitAsync(TimeSpan.FromSeconds(2));Assert.Equal(2,calls);}
        finally {stop.Cancel();await service;}
    }
    [Fact]
    public async Task Missing_or_foreign_logical_schedule_fails_before_maintenance()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>BusinessServiceSchedule.RunAsync("missing",TimeSpan.FromSeconds(5),clock,null,
            _=>throw new Exception("Must not execute"),default));
    }
}
