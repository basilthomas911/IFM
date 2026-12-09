using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

[CollectionDefinition("Ordered ITI replay context", DisableParallelization = true)]
public sealed class OrderedItiReplayContextCollection;

/// <summary>Actual ordered reader, source consumer boundary and durable ES queue.
/// A controlled consumer failure stops before the absent command owner, preserving
/// original input/effect evidence rather than claiming successful trade processing.</summary>
[Collection("Ordered ITI replay context")]
public sealed class ReplayOrderedItiDispatchContextTests
{
    [Fact]
    public async Task LateFrameSourceCapturePrecedesHandlerRestorationAndShutdownJoinsItsConsumer()
    {
        var root = Path.Combine(Path.GetTempPath(), "ifm-ordered-context-" + Guid.NewGuid().ToString("N"));
        var oldHealth = FuturesItiOrderedIngress.AllowsEntries; var oldReason = FuturesItiOrderedIngress.StatusReason;
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("Controlled source-consumer failure: original WAL remains pending.");
        FuturesItiOrderedRuntime? runtime = null;
        try
        {
            await using var sourceWal = new FuturesItiInputWal(Path.Combine(root, "source"));
            await using var esQueue = new EsDailyNativeInputQueue(Path.Combine(root, "es"), registry, clock);
            var context = Substitute.For<IFuturesItiSignalRealtimeContext>(); context.BusinessClock.Returns(clock);
            var container = Substitute.For<IContainerInstance>(); container.Resolve<IReplayDeferredWorkTracker>().Returns(registry);
            context.Container.Returns(container);
            context.Telemetry.Returns(new FuturesItiSignalRuntimeTelemetry(clock)); context.HealthEvidence.Returns(new LivePipelineEvidence(clock));
            context.Logger.Returns(NullLogger<FuturesItiSignalRealtimeActor>.Instance);
            var consumer = Substitute.For<IEsDailyOrderedSourceConsumer>(); context.EsDailySourceConsumer.Returns(consumer);
            consumer.ConsumeAsync(Arg.Any<IReadOnlyList<GenerateFuturesItiSignalCommand>>(), Arg.Any<CancellationToken>())
                .Returns(call => new ValueTask(CaptureAsync(call.Arg<IReadOnlyList<GenerateFuturesItiSignalCommand>>(), call.Arg<CancellationToken>())));
            async Task CaptureAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> commands, CancellationToken token)
            {
                // This is the actual selected source queue operation, invoked BEFORE
                // the command actor could restore any individual command's origin.
                await esQueue.AppendAsync(commands, token); reached.SetResult(); await release.Task;
                throw failure;
            }
            var startup = barrier.BeginFrame(clock.Identity, 1);
            using (registry.EnterRoot(startup))
                runtime = (FuturesItiOrderedRuntime)Activator.CreateInstance(typeof(FuturesItiOrderedRuntime), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [context, sourceWal, root], null)!;
            startup.CompleteAfterDurableEffectsRegistered();
            clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(1)); var frame = barrier.BeginFrame(clock.Identity, 2);
            using (registry.EnterRoot(frame))
            {
                var at = clock.GetUtcNow().UtcDateTime;
                var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 42, Guid.NewGuid(), 1, 1, at, at);
                var input = new GenerateFuturesItiSignalCommand("ES20261218", new(2026, 11, 4), TimeFrameType.Daily, at, 6100, 20)
                { InputsFrozen = true, SourceCursor = cursor, CommandId = EsDailyNativeCommandFactory.SourceIdentity("ES20261218", new(2026, 11, 4), cursor) };
                MessageOrigins.Capture(input, clock); var bytes = FuturesItiJournalEnvelope.Encode(input);
                var position = await sourceWal.AppendAsync(bytes, default);
                var queuedType = typeof(FuturesItiOrderedRuntime).GetNestedType("Queued", BindingFlags.NonPublic)!;
                var queued = Activator.CreateInstance(queuedType, [input, position])!;
                await (ValueTask)typeof(FuturesItiOrderedRuntime).GetMethod("EnqueueFrozenAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(runtime, [queued, CancellationToken.None])!;
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var stop = runtime.DisposeAsync().AsTask(); Assert.False(stop.IsCompleted);
                var lease = Assert.IsType<EsDailyNativeInputQueue.Lease>(await esQueue.PeekAsync(default));
                Assert.NotNull(lease.ReplayEffect);
                using (lease.ReplayEffect.EnterDispatchContext()) Assert.Equal(frame.FrameId, clock.ReplayFrameId);
                Assert.Equal(frame.FrameId, MessageOrigins.Get(lease.Sources[0])!.ReplayFrameId);
                Assert.NotEqual(startup.FrameId, MessageOrigins.Get(lease.Sources[0])!.ReplayFrameId);
                release.SetResult(); await stop.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Contains("Controlled source-consumer failure", runtime.DrainStatus.ToString());
                var retained = new List<FuturesItiInputWal.Record>(); await foreach (var row in sourceWal.ReplayAsync()) retained.Add(row);
                Assert.Equal(bytes, Assert.Single(retained).Payload);
                Assert.True(barrier.OutstandingCount > 0); // Failed/pending ES work is NOT falsely acknowledged.
            }
            frame.CompleteAfterDurableEffectsRegistered();
        }
        finally
        {
            release.TrySetResult(); if (runtime is not null) await runtime.DisposeAsync();
            FuturesItiOrderedIngress.SetHealth(oldHealth, oldReason);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
