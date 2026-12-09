using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventProjector.Realtime.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual actor, receipt recovery, projector and scheduler; the database
/// and transport are held test boundaries, not historical trading evidence.</summary>
public sealed class ReplayTdiRecoverySchedulingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OwningContextFactoryPreservesSingleClockReceiptsAndScheduler(bool replay)
    {
        using var s = new Scope(); using var actors = new Container();
        var services = new ServiceCollection();
        if (replay) services.AddSingleton<IReplayBusinessScheduler>(s.Scheduler);
        services.AddSimpleInjector(actors, options => options.DisposeContainerWithServiceProvider = false);
        actors.RegisterInstance(Substitute.For<IActorSupervisor>());
        actors.RegisterInstance<IRealtimeProjector<FuturesTdiSignalRealtimeActor>>(s.Scenario.Projector);
        actors.RegisterInstance<IDbContextFactory>(s.Scenario.Factory);
        actors.RegisterInstance<ILogger<FuturesTdiSignalRealtimeActor>>(NullLogger<FuturesTdiSignalRealtimeActor>.Instance);
        actors.RegisterInstance(s.Receipts);
        TimeProvider clock = replay ? s.Clock : TimeProvider.System;
        TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.TdiActorContextRegistration.Register(actors, clock);
        using var provider = services.BuildServiceProvider(); provider.UseSimpleInjector(actors);
        actors.Verify();
        var context = Assert.IsType<FuturesTdiSignalRealtimeContext>(actors.GetInstance<IRealtimeActorContext<FuturesTdiSignalRealtimeActor>>());
        Assert.Same(context, actors.GetInstance<IEventActorContext<FuturesTdiSignalRealtimeActor>>());
        Assert.Same(clock, context.TimeProvider); Assert.Same(s.Receipts, context.Receipts);
        if (replay) Assert.Same(s.Scheduler, context.ReplayScheduler); else Assert.Null(context.ReplayScheduler);
    }

    [Fact]
    public async Task RecoveryUsesEachNewFrameAfterStartupScopeExpiresAndPreservesOriginalResult()
    {
        using var s = new Scope(); await s.StartAsync();
        var observed = new List<Guid>();
        s.Scenario.WriteDatabase = _ => { observed.Add(s.Clock.ReplayFrameId!.Value); return Task.CompletedTask; };
        for (var index = 1; index <= 3; index++)
        {
            s.Clock.AdvanceClockTo(s.Start.AddSeconds(index)); var frame = s.Barrier.BeginFrame(s.Clock.Identity, index + 1);
            using (s.Registry.EnterRoot(frame))
            {
                var original = s.Prepare(index);
                await s.Scheduler.DispatchDueAsync(frame, default);
                Assert.Empty(s.Receipts.Pending()); Assert.Equal(index, s.Scenario.DatabaseWrites);
                Assert.Same(original.Generated, s.Scenario.Sources[^1]);
                Assert.Same(original.Completed, s.Scenario.Completions[^1]);
                Assert.Equal(frame.FrameId, MessageOrigins.Get(s.Scenario.Sources[^1])!.ReplayFrameId);
                Assert.Equal(s.Clock.GetUtcNow().UtcDateTime, original.Generated.ReceivedOn);
                Assert.Equal(frame.FrameId, observed[^1]);
            }
            frame.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, s.Barrier.OutstandingCount);
        }
        Assert.Equal(3, observed.Distinct().Count()); await s.Actor.StopApplicationAsync(); Assert.Empty(s.Scheduler.RegisteredOwners);
    }

    [Fact]
    public async Task ShutdownJoinsActualPendingProjectorWorkBeforeStoppingTheProjector()
    {
        using var s = new Scope(); await s.StartAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Scenario.WriteDatabase = async _ => { entered.SetResult(); await release.Task; };
        s.Clock.AdvanceClockTo(s.Start.AddSeconds(1)); var frame = s.Barrier.BeginFrame(s.Clock.Identity, 2);
        using (s.Registry.EnterRoot(frame))
        {
            s.Prepare(1); var callback = s.Scheduler.DispatchDueAsync(frame, default).AsTask();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            var stop = s.Actor.StopApplicationAsync().AsTask(); Assert.False(stop.IsCompleted); Assert.False(callback.IsCompleted);
            release.SetResult();
            // Cancellation prevents any remaining completion publication, but cannot
            // abandon a database call which was already admitted.
            try { await callback; } catch (OperationCanceledException) { }
            await stop;
        }
        frame.CompleteAfterDurableEffectsRegistered(); Assert.Empty(s.Scheduler.RegisteredOwners); Assert.Null(s.Clock.NextTimerUtc);
    }

    [Fact]
    public async Task RealProjectorFailureFailsTheTimerFrameAndRetainsPendingReceipt()
    {
        using var s = new Scope(); await s.StartAsync(); s.Scenario.FailDatabase = true;
        s.Clock.AdvanceClockTo(s.Start.AddSeconds(1)); var frame = s.Barrier.BeginFrame(s.Clock.Identity, 2);
        using (s.Registry.EnterRoot(frame))
        {
            s.Prepare(1);
            await Assert.ThrowsAsync<IOException>(() => s.Scheduler.DispatchDueAsync(frame, default).AsTask());
            Assert.Single(s.Receipts.Pending()); Assert.Equal(0, s.Scenario.DatabaseWrites);
        }
        frame.CompleteAfterDurableEffectsRegistered(); await s.Actor.StopApplicationAsync();
    }

    [Fact]
    public async Task RetiredActorGenerationCannotRecoverPendingResults()
    {
        using var s = new Scope(); await s.StartAsync();
        s.Actor.RetireRealtimeGeneration(); s.Clock.AdvanceClockTo(s.Start.AddSeconds(1));
        var frame = s.Barrier.BeginFrame(s.Clock.Identity, 2);
        using (s.Registry.EnterRoot(frame))
        {
            s.Prepare(1);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.Scheduler.DispatchDueAsync(frame, default).AsTask());
            Assert.Single(s.Receipts.Pending()); Assert.Equal(0, s.Scenario.DatabaseWrites); Assert.Empty(s.Scenario.Sources);
        }
        frame.CompleteAfterDurableEffectsRegistered(); await s.Actor.StopApplicationAsync();
    }

    sealed class Scope : IDisposable
    {
        internal readonly DateTimeOffset Start = new(2026, 8, 25, 14, 10, 0, TimeSpan.Zero);
        internal readonly ReplayTimeProvider Clock;
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal readonly FuturesTdiResultReceipts Receipts = new();
        internal readonly TdiReceiptFixture.Scenario Scenario;
        internal readonly TestActor Actor;
        readonly FuturesTdiSignalRealtimeState preparation;
        internal Scope()
        {
            Clock = new(Start, new(Guid.NewGuid(), 1)); Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Scheduler = new(Clock, Barrier, Registry);
            var context = Substitute.For<IFuturesTdiSignalRealtimeContext>();
            Scenario = new(Receipts, context); context.TimeProvider.Returns(Clock); context.ReplayScheduler.Returns(Scheduler);
            context.Receipts.Returns(Receipts); context.Projector.Returns(Scenario.Projector); context.DbFactory.Returns(Scenario.Factory);
            context.Logger.Returns(NullLogger<FuturesTdiSignalRealtimeActor>.Instance);
            Actor = new(context); preparation = new(Receipts, Clock);
        }
        internal async Task StartAsync()
        {
            var root = Barrier.BeginFrame(Clock.Identity, 1);
            using (Registry.EnterRoot(root)) { await Scenario.Start(); await Actor.ActivateAsync(); }
            root.CompleteAfterDurableEffectsRegistered();
        }
        internal FuturesTdiResultReceipt Prepare(int index)
        {
            var source = TdiReceiptFixture.Source(index);
            Assert.True(preparation.TryEvaluate(source, source.FuturesRsiSignals, FuturesTdiConfiguration.Standard, out var value));
            return Receipts.Find(value.Generated.Id)!;
        }
        public void Dispose() { Scheduler.Dispose(); Receipts.Dispose(); }
    }
    sealed class TestActor(IFuturesTdiSignalRealtimeContext context) : FuturesTdiSignalRealtimeActor(context)
    {
        internal async ValueTask ActivateAsync() { await base.OnApplicationStartup(context, default); IsRunning = true; }
        internal ValueTask StopApplicationAsync() => base.OnShutdown(context);
    }
}
