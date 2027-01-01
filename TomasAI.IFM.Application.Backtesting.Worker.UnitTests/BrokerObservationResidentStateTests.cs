using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using BrokerEnvironment = TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Logical reader ownership only. No actor, broker execution or database is started.
public sealed class BrokerObservationResidentStateTests
{
    sealed class Run
    {
        internal ResidentReplayRunContext Context = null!;
        internal readonly Channel<BrokerObservation> Orders = Channel.CreateBounded<BrokerObservation>(8);
        internal readonly Channel<Guid> Acknowledged = Channel.CreateBounded<Guid>(8);
        internal readonly ITradeBroker Broker = Substitute.For<ITradeBroker>();
        internal BrokerOrderObservationBridge.RunState OrderState = null!;
        internal BrokerAccountObservationBridge.RunState AccountState = null!;
        internal int OrderSubscriptions, AccountSubscriptions, Resynchronizations, AccountAttempts;
    }
    sealed class Accessor(ResidentReplayRunRouter router) : IBrokerOrderObservationRunAccessor, IBrokerAccountObservationRunAccessor
    {
        BrokerOrderObservationBridge.RunState IBrokerOrderObservationRunAccessor.RequireCurrent() => router.RequireCurrent().RequireState<Run>().OrderState;
        BrokerAccountObservationBridge.RunState IBrokerAccountObservationRunAccessor.RequireCurrent() => router.RequireCurrent().RequireState<Run>().AccountState;
        IBrokerOrderObservationRunLease IBrokerOrderObservationRunAccessor.CaptureCurrent() => new Lease(router.CaptureCurrent());
        IBrokerAccountObservationRunLease IBrokerAccountObservationRunAccessor.CaptureCurrent() => new Lease(router.CaptureCurrent());
        sealed class Lease(ResidentReplayRunRouter.CapturedRun captured) : IBrokerOrderObservationRunLease, IBrokerAccountObservationRunLease
        {
            BrokerOrderObservationBridge.RunState IBrokerOrderObservationRunLease.State => captured.Context.RequireState<Run>().OrderState;
            BrokerAccountObservationBridge.RunState IBrokerAccountObservationRunLease.State => captured.Context.RequireState<Run>().AccountState;
            public IDisposable Enter() => captured.Enter();
            public void Dispose() => captured.Dispose();
        }
    }
    static async IAsyncEnumerable<BrokerObservation> Quiet([EnumeratorCancellation] CancellationToken token)
    { await Task.Delay(Timeout.Infinite, token); yield break; }
    static Run Register(ResidentReplayRunRouter router)
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var work = new ReplayCausalWorkRegistry(clock, barrier);
        var run = new Run(); run.OrderState = new(clock.Identity.RunId, run.Broker); run.AccountState = new(clock.Identity.RunId, run.Broker);
        run.Context = router.Register(clock, barrier, work, run);
        run.Broker.AccountAlias.Returns("PAPER"); run.Broker.Environment.Returns(BrokerEnvironment.Emulator);
        run.Broker.HasRecoverableOrderObservations.Returns(true);
        run.Broker.ObserveOrdersAsync(Arg.Any<CancellationToken>()).Returns(call => {
            Assert.Same(run.Context, router.RequireCurrent()); Interlocked.Increment(ref run.OrderSubscriptions);
            return run.Orders.Reader.ReadAllAsync(call.Arg<CancellationToken>()); });
        run.Broker.AcknowledgeOrderObservationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => {
            Assert.Same(run.Context, router.RequireCurrent()); Assert.True(run.Acknowledged.Writer.TryWrite(call.Arg<Guid>())); return ValueTask.CompletedTask; });
        var snapshot = new BrokerAccountSnapshot("PAPER", "USD", 100000, 100000, true, true, 1, clock.GetUtcNow().UtcDateTime, []) { SourceSequence = 1 };
        run.Broker.ResynchronizeAccountAsync(Arg.Any<CancellationToken>()).Returns(_ => {
            Assert.Same(run.Context, router.RequireCurrent()); Interlocked.Increment(ref run.Resynchronizations); return ValueTask.FromResult(snapshot); });
        run.Broker.GetAccountSnapshotAsync(Arg.Any<CancellationToken>()).Returns(_ => {
            Assert.Same(run.Context, router.RequireCurrent()); return ValueTask.FromResult(snapshot); });
        run.Broker.ObserveAccountAsync(Arg.Any<CancellationToken>()).Returns(call => {
            Assert.Same(run.Context, router.RequireCurrent()); Interlocked.Increment(ref run.AccountSubscriptions); return Quiet(call.Arg<CancellationToken>()); });
        return run;
    }
    static (IActorSupervisor Supervisor, IJSActorProducer Producer) Messaging()
    {
        var supervisor = Substitute.For<IActorSupervisor>(); supervisor.IsReady.Returns(true);
        var producer = Substitute.For<IJSActorProducer>(); supervisor.GetJSProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        return (supervisor, producer);
    }
    static BrokerObservation Fact() => new() { Kind = BrokerObservationKind.Acknowledged, ObservationId = Guid.NewGuid(), AccountAlias = "PAPER",
        BrokerOrderId = $"1.1.1.{Guid.NewGuid():N}.{Guid.NewGuid():N}", OperationId = Guid.NewGuid(),
        OccurredAtUtc = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc), SourceEpoch = 1, SourceSequence = 1 };

    [Fact]
    public void ExistingNormalSingletonRegistrationsStillResolveWithoutAConstructorPolicyChange()
    {
        using var container = new SimpleInjector.Container();
        container.RegisterInstance(Substitute.For<ITradeBroker>());
        container.RegisterInstance(Substitute.For<IActorSupervisor>());
        container.RegisterInstance<ILogger<BrokerOrderObservationBridge>>(NullLogger<BrokerOrderObservationBridge>.Instance);
        container.RegisterInstance<ILogger<BrokerAccountObservationBridge>>(NullLogger<BrokerAccountObservationBridge>.Instance);
        container.RegisterSingleton<BrokerOrderObservationBridge>();
        container.RegisterSingleton<BrokerAccountObservationBridge>();
        Assert.Same(container.GetInstance<BrokerOrderObservationBridge>(), container.GetInstance<BrokerOrderObservationBridge>());
        Assert.Same(container.GetInstance<BrokerAccountObservationBridge>(), container.GetInstance<BrokerAccountObservationBridge>());
    }

    [Fact]
    public async Task ResidentStartupDoesNotSelectOrSubscribeAnyRun()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new Accessor(router);
        var first = Register(router); var second = Register(router); var messaging = Messaging();
        await using var orders = BrokerOrderObservationBridge.CreateResident(Substitute.For<ITradeBroker>(), messaging.Supervisor, NullLogger<BrokerOrderObservationBridge>.Instance, accessor);
        await using var accounts = BrokerAccountObservationBridge.CreateResident(Substitute.For<ITradeBroker>(), messaging.Supervisor, NullLogger<BrokerAccountObservationBridge>.Instance, accessor);
        await orders.StartAsync(); await accounts.StartAsync();
        Assert.Equal(0, first.OrderSubscriptions + second.OrderSubscriptions + first.AccountSubscriptions + second.AccountSubscriptions);
        Assert.Equal(0, first.Resynchronizations + second.Resynchronizations);
        Assert.Throws<InvalidOperationException>(() => orders.AttachRunAsync());
        Assert.Throws<InvalidOperationException>(() => accounts.AttachRunAsync());
        Assert.Throws<InvalidOperationException>(() => accounts.ConfirmedSnapshots);
    }

    [Fact]
    public async Task SameOrderBridgeKeepsOriginalPublicationAndAckScopeUntilEachReaderJoins()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new Accessor(router);
        var first = Register(router); var second = Register(router); var messaging = Messaging();
        var published = new ConcurrentQueue<(Guid Run, Guid Observation)>();
        async Task Publish(BrokerOrderObservationReceivedEvent fact) {
            var context = router.RequireCurrent(); await Task.Yield(); Assert.Same(context, router.RequireCurrent());
            published.Enqueue((context.RunId, fact.Observation.ObservationId)); }
        messaging.Producer.SendAsync<BrokerOrderObservationReceivedEvent, BrokerOrderId>(Arg.Any<ActorSubject>(), Arg.Any<BrokerOrderObservationReceivedEvent>(), Arg.Any<CancellationToken>())
            .Returns(call => new ValueTask(Publish(call.Arg<BrokerOrderObservationReceivedEvent>()!)));
        await using var bridge = BrokerOrderObservationBridge.CreateResident(Substitute.For<ITradeBroker>(), messaging.Supervisor, NullLogger<BrokerOrderObservationBridge>.Instance, accessor);
        await bridge.StartAsync();
        using (router.EnterRun(first.Context)) { await bridge.AttachRunAsync(); await bridge.AttachRunAsync(); }
        using (router.EnterRun(second.Context)) await bridge.AttachRunAsync();
        var a = Fact(); var b = Fact(); Assert.True(first.Orders.Writer.TryWrite(a)); Assert.True(second.Orders.Writer.TryWrite(b));
        Assert.Equal(a.ObservationId, await first.Acknowledged.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(b.ObservationId, await second.Acknowledged.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains((first.Context.RunId, a.ObservationId), published); Assert.Contains((second.Context.RunId, b.ObservationId), published);
        Assert.Equal(1, first.OrderSubscriptions); Assert.Equal(1, second.OrderSubscriptions);
        Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        using (router.EnterRun(first.Context)) await bridge.StopRunAsync(); router.Release(first.Context);
        var later = Fact(); Assert.True(second.Orders.Writer.TryWrite(later));
        Assert.Equal(later.ObservationId, await second.Acknowledged.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        await bridge.StopAsync(); router.Release(second.Context);
    }

    [Fact]
    public async Task SameAccountBridgeKeepsIndependentPendingPayloadHealthAndResynchronization()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new Accessor(router);
        var first = Register(router); var second = Register(router); var messaging = Messaging();
        var published = new ConcurrentQueue<(Guid Run, BrokerAccountSnapshotObservedEvent Event)>();
        messaging.Producer.SendAsync<BrokerAccountSnapshotObservedEvent, BrokerAccountId>(Arg.Any<ActorSubject>(), Arg.Any<BrokerAccountSnapshotObservedEvent>(), Arg.Any<CancellationToken>()).Returns(call => {
            var run = router.RequireCurrent().RequireState<Run>(); published.Enqueue((run.Context.RunId, call.Arg<BrokerAccountSnapshotObservedEvent>()!));
            if (Interlocked.Increment(ref run.AccountAttempts) == 1 && ReferenceEquals(run, first))
                return ValueTask.FromException(new IOException("Controlled original Run publication retry"));
            return ValueTask.CompletedTask; });
        await using var bridge = BrokerAccountObservationBridge.CreateResident(Substitute.For<ITradeBroker>(), messaging.Supervisor, NullLogger<BrokerAccountObservationBridge>.Instance, accessor);
        await bridge.StartAsync();
        using (router.EnterRun(first.Context)) await bridge.AttachRunAsync();
        using (router.EnterRun(second.Context)) { await bridge.AttachRunAsync(); await bridge.AttachRunAsync(); }
        foreach (var run in new[] { first, second }) {
            using var scope = router.EnterRun(run.Context); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (bridge.ConfirmedSnapshots == 0 || !bridge.IsHealthy) await Task.Delay(5, timeout.Token);
            Assert.Equal(1, bridge.ConfirmedSnapshots); Assert.Null(bridge.LastFailure); }
        var original = published.Where(x => x.Run == first.Context.RunId).ToArray();
        Assert.Equal(2, original.Length); Assert.Equal(original[0].Event.Snapshot, original[1].Event.Snapshot);
        Assert.Single(published, x => x.Run == second.Context.RunId);
        Assert.Equal(1, first.Resynchronizations); Assert.Equal(1, second.Resynchronizations);
        Assert.Equal(1, first.AccountSubscriptions); Assert.Equal(1, second.AccountSubscriptions);
        Assert.Equal(original[1].Event.Id, published.Single(x => x.Run == second.Context.RunId).Event.Id);
        await bridge.StopAsync(); router.Release(first.Context); router.Release(second.Context);
    }
}
