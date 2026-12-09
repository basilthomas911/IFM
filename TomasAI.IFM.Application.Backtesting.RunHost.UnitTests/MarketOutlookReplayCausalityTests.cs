using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual local channel, processor, SQL publication boundary and console
/// decorator under a real replay frame. No historical strategy results claimed.</summary>
public sealed class MarketOutlookReplayCausalityTests
{
    sealed class Scope
    {
        internal readonly ReplayTimeProvider Clock = new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal Scope() { Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Registry.RequireFrames(); }
        internal EodMarketOutlookUpdate Update() => new() { UpdateId = Guid.NewGuid(), EntityId = new("ESZ26", new(2026, 11, 4)),
            ReceivedAtUtc = Clock.GetUtcNow().UtcDateTime, MarketDataAsOfUtc = Clock.GetUtcNow().UtcDateTime,
            Eod = new("ESZ26", new(2026, 11, 4), "ES", 5_000m, 5_100m, 4_900m, 5_050m, 1_000) };
    }

    [Fact]
    public async Task SubmittedUpdateRetainsFrameUntilActualPersistenceAndConsolePublicationFinish()
    {
        var s = new Scope(); var metrics = new MarketOutlookProcessorMetrics();
        var channel = new MarketOutlookUpdateChannel(metrics, replay: s.Registry, replayBinding: s.Registry);
        var db = Substitute.For<IMarketDataDbContext>(); var factory = Substitute.For<IDbContextFactory>(); factory.MarketDataDb.Returns(db);
        var producer = Substitute.For<IActorProducer>(); var supervisor = Substitute.For<IActorSupervisor>(); supervisor.GetProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        var store = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid? storageFrame = null; StatusConsoleLoggedEvent? consoleMessage = null;
        db.UpsertMarketOutlookSnapshotAsync(Arg.Any<MarketOutlookReadModel>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_ => { storageFrame = s.Clock.ReplayFrameId; return store.Task; });
        var console = Substitute.For<IStatusConsoleEventProducer>(); console.IsRunning.Returns(true);
        console.PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>()).Returns(call =>
        { consoleMessage = call.Arg<StatusConsoleLoggedEvent>(); return new ValueTask(notice.Task); });
        using var latest = new LatestMarketOutlookSnapshotPublisher(factory, supervisor, new(MarketOutlookSnapshotSource.DatabentoLive),
            NullLogger<LatestMarketOutlookSnapshotPublisher>.Instance, replayBinding: s.Registry, replayEffects: s.Registry);
        using var decorator = new MarketOutlookConsolePublisher(latest, console, s.Clock, NullLogger<MarketOutlookConsolePublisher>.Instance, s.Registry);
        var cache = new MarketOutlookHotCache();
        using var processor = new MarketOutlookUpdateProcessor(channel, channel, cache, cache, decorator, metrics,
            NullLogger<MarketOutlookUpdateProcessor>.Instance, timeProvider: s.Clock);
        await latest.StartAsync(default); await decorator.StartAsync(default); await processor.StartAsync(default);
        try
        {
            var root = s.Barrier.BeginFrame(s.Clock.Identity, 1);
            using (s.Registry.EnterRoot(root)) channel.Submit(s.Update());
            root.CompleteAfterDurableEffectsRegistered();
            await Until(() => storageFrame.HasValue);
            Assert.Equal(root.FrameId, storageFrame); Assert.True(s.Barrier.OutstandingCount > 0); Assert.Null(consoleMessage);
            store.SetResult(); await Until(() => consoleMessage is not null);
            Assert.Equal(root.FrameId, MessageOrigins.Get(consoleMessage!)!.ReplayFrameId);
            Assert.True(s.Barrier.OutstandingCount > 0);
            notice.SetResult(); await Until(() => s.Barrier.OutstandingCount == 0);
            await db.Received(1).UpsertMarketOutlookSnapshotAsync(Arg.Any<MarketOutlookReadModel>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
            await producer.Received(1).SendAsync<MarketOutlookSnapshotInsertedEvent, MarketOutlookEntityId>(Arg.Any<ActorSubject>(),
                Arg.Is<MarketOutlookSnapshotInsertedEvent>(value => MessageOrigins.Get(value)!.ReplayFrameId == root.FrameId), Arg.Any<CancellationToken>());
            Assert.Null(s.Clock.NextTimerUtc); // No physical persistence timer converted into a false business clock timer.
        }
        finally { store.TrySetResult(); notice.TrySetResult(); await processor.StopAsync(default); await decorator.StopAsync(default); await latest.StopAsync(default); }
    }

    [Fact]
    public async Task ReplayQueueCannotCoalesceAwayAnAdmittedCausalUpdate()
    {
        var s = new Scope(); var channel = new MarketOutlookUpdateChannel(new MarketOutlookProcessorMetrics(), 1, s.Registry, s.Registry);
        var root = s.Barrier.BeginFrame(s.Clock.Identity, 1);
        using (s.Registry.EnterRoot(root))
        {
            channel.Submit(s.Update());
            var error = Assert.Throws<InvalidOperationException>(() => channel.Submit(s.Update()));
            Assert.Equal("REPLAY.OUTLOOK.CHANNEL_CAPACITY_EXCEEDED", error.Message);
        }
        root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(1, s.Barrier.OutstandingCount);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var reader = channel.ReadAllAsync(stop.Token).GetAsyncEnumerator(stop.Token);
        Assert.True(await reader.MoveNextAsync());
        using (reader.Current.ReplayWork!.EnterProcessingContext()) reader.Current.ReplayWork.ConfirmCompleted();
        Assert.Equal(0, s.Barrier.OutstandingCount); Assert.Equal(1, channel.PendingCount);
    }

    [Fact]
    public async Task AmbiguousStorageFailureCannotBeCalledDurablyCompleteOrPublishAFalseSnapshot()
    {
        var s = new Scope(); var db = Substitute.For<IMarketDataDbContext>(); var factory = Substitute.For<IDbContextFactory>(); factory.MarketDataDb.Returns(db);
        db.UpsertMarketOutlookSnapshotAsync(Arg.Any<MarketOutlookReadModel>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new IOException("Synthetic ambiguous storage failure")));
        var supervisor = Substitute.For<IActorSupervisor>();
        using var publisher = new LatestMarketOutlookSnapshotPublisher(factory, supervisor, new(MarketOutlookSnapshotSource.DatabentoLive),
            NullLogger<LatestMarketOutlookSnapshotPublisher>.Instance, replayBinding: s.Registry, replayEffects: s.Registry);
        var root = s.Barrier.BeginFrame(s.Clock.Identity, 1);
        using (s.Registry.EnterRoot(root))
        {
            var update = s.Update(); var snapshot = new MarketOutlookReadModel { ContractId = update.EntityId.ContractId,
                ValueDate = update.EntityId.ValueDate, FuturesEodData = update.Eod,
                UpdatedAtUtc = s.Clock.GetUtcNow().UtcDateTime, MarketDataAsOfUtc = s.Clock.GetUtcNow().UtcDateTime };
            await Assert.ThrowsAsync<IOException>(() => publisher.PublishAsync(update, snapshot, default).AsTask());
        }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(1, s.Barrier.OutstandingCount);
        Assert.Empty(supervisor.ReceivedCalls());
    }

    [Fact]
    public async Task MissingReplayConsoleBindingFailsBeforeCallingAnyPublisher()
    {
        var s = new Scope(); var inner = Substitute.For<IMarketOutlookSnapshotPublisher>();
        using var publisher = new MarketOutlookConsolePublisher(inner, Substitute.For<IStatusConsoleEventProducer>(), s.Clock,
            NullLogger<MarketOutlookConsolePublisher>.Instance);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(s.Update(), new(), default).AsTask());
        Assert.Equal("REPLAY.OUTLOOK.CONSOLE_CLOCK_MISMATCH", error.Message);
        Assert.Empty(inner.ReceivedCalls());
    }

    static async Task Until(Func<bool> condition)
    { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)); while (!condition()) await Task.Delay(10, timeout.Token); }
}
