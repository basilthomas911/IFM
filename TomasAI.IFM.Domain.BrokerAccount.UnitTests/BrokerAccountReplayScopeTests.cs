using System.Runtime.CompilerServices;
using Xunit;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.BrokerAccount.UnitTests;

public sealed class BrokerAccountReplayScopeTests
{
    class Context : IBrokerObservationReplayContext
    {
        internal readonly AsyncLocal<bool> Active = new();
        internal readonly TaskCompletionSource Published = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource PublishedTwice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Confirmations;
        internal long ExpectedSequence = 1;
        public IDisposable EnterAccountSnapshot(long generation, long sourceSequence)
        { Assert.Equal(1, generation); Assert.Equal(ExpectedSequence, sourceSequence); Active.Value = true; return new Scope(this); }
        public virtual void ConfirmAccountSnapshotPublished(long generation, long sourceSequence)
        { Assert.False(Active.Value); if (Interlocked.Increment(ref Confirmations) == 2) PublishedTwice.TrySetResult(); Published.TrySetResult(); }
        public IDisposable? EnterOrder(Guid observationId) => throw new InvalidOperationException("Unexpected order scope.");
        public void ConfirmOrderPublished(Guid observationId) => throw new InvalidOperationException("Unexpected order publication.");
        sealed class Scope(Context owner) : IDisposable { public void Dispose() => owner.Active.Value = false; }
    }
    sealed class ControlledContext : Context, IBrokerObservationReplayContext
    {
        readonly Channel<bool> requests = Channel.CreateBounded<bool>(1);
        internal readonly TaskCompletionSource Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int pending;
        public bool ControlledAccountPublication => true;
        public bool HasPendingAccountSnapshots => Volatile.Read(ref pending) != 0;
        public async ValueTask WaitForAccountPublicationAsync(CancellationToken token)
        { Waiting.TrySetResult(); _ = await requests.Reader.ReadAsync(token); }
        internal void Request() { Volatile.Write(ref pending, 1); Assert.True(requests.Writer.TryWrite(true)); }
        public override void ConfirmAccountSnapshotPublished(long generation, long sourceSequence)
        { Volatile.Write(ref pending, 0); base.ConfirmAccountSnapshotPublished(generation, sourceSequence); }
    }
    static async IAsyncEnumerable<BrokerObservation> Quiet([EnumeratorCancellation] CancellationToken token)
    { await Task.Delay(Timeout.Infinite, token); yield break; }

    [Fact]
    public async Task Controlled_account_publication_waits_for_an_explicit_request_and_does_not_physically_poll_or_subscribe()
    {
        var context = new ControlledContext(); var broker = Substitute.For<ITradeBroker>();
        broker.ReplayObservationContext.Returns(context); broker.AccountAlias.Returns("EMU"); broker.Environment.Returns(BrokerEnvironment.Emulator);
        var first = new BrokerAccountSnapshot("EMU", "USD", 100000, 90000, true, true, 1,
            new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc), []) { SourceSequence = 1 };
        broker.ResynchronizeAccountAsync(Arg.Any<CancellationToken>()).Returns(first);
        var reads = 0;
        broker.GetAccountSnapshotAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        { Interlocked.Increment(ref reads); return ValueTask.FromResult(first with { SourceSequence = 2 }); });
        var supervisor = Substitute.For<IActorSupervisor>(); supervisor.IsReady.Returns(true);
        var producer = Substitute.For<IJSActorProducer>(); supervisor.GetJSProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        producer.SendAsync<BrokerAccountSnapshotObservedEvent, BrokerAccountId>(Arg.Any<ActorSubject>(),
            Arg.Any<BrokerAccountSnapshotObservedEvent>(), Arg.Any<CancellationToken>()).Returns(_ =>
        { Assert.True(context.Active.Value); return ValueTask.CompletedTask; });
        await using var bridge = new BrokerAccountObservationBridge(broker, supervisor, NullLogger<BrokerAccountObservationBridge>.Instance, TimeSpan.FromMilliseconds(10));
        await bridge.StartAsync(); await context.Published.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await context.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(0, reads);
        context.ExpectedSequence = 2; context.Request();
        await context.PublishedTwice.Task.WaitAsync(TimeSpan.FromSeconds(5)); await bridge.StopAsync();
        Assert.Equal(1, reads); Assert.Equal(2, context.Confirmations);
        broker.DidNotReceive().ObserveAccountAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Account_bridge_restores_context_for_each_retry_and_confirms_only_a_successful_publication(bool retry)
    {
        var context = new Context(); var broker = Substitute.For<ITradeBroker>();
        broker.ReplayObservationContext.Returns(context); broker.AccountAlias.Returns("EMU"); broker.Environment.Returns(BrokerEnvironment.Emulator);
        var snapshot = new BrokerAccountSnapshot("EMU", "USD", 100000, 90000, true, true, 1,
            new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc), []) { SourceSequence = 1 };
        broker.ResynchronizeAccountAsync(Arg.Any<CancellationToken>()).Returns(snapshot);
        broker.GetAccountSnapshotAsync(Arg.Any<CancellationToken>()).Returns(snapshot);
        broker.ObserveAccountAsync(Arg.Any<CancellationToken>()).Returns(call => Quiet(call.Arg<CancellationToken>()));
        var supervisor = Substitute.For<IActorSupervisor>(); supervisor.IsReady.Returns(true); var producer = Substitute.For<IJSActorProducer>();
        supervisor.GetJSProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        var attempts = 0;
        async Task Publish()
        {
            Assert.True(context.Active.Value); await Task.Yield(); Assert.True(context.Active.Value);
            if (retry && Interlocked.Increment(ref attempts) == 1) throw new IOException("Controlled account publication retry.");
        }
        producer.SendAsync<BrokerAccountSnapshotObservedEvent, BrokerAccountId>(Arg.Any<ActorSubject>(),
            Arg.Any<BrokerAccountSnapshotObservedEvent>(), Arg.Any<CancellationToken>()).Returns(_ => new ValueTask(Publish()));
        await using var bridge = new BrokerAccountObservationBridge(broker, supervisor, NullLogger<BrokerAccountObservationBridge>.Instance, TimeSpan.FromMilliseconds(10));
        await bridge.StartAsync(); await context.Published.Task.WaitAsync(TimeSpan.FromSeconds(5)); await bridge.StopAsync();
        Assert.Equal(1, context.Confirmations); Assert.False(context.Active.Value);
    }

    [Fact]
    public async Task Controlled_unresolved_checkpoint_is_reread_after_recovery_instead_of_freezing_an_incomplete_payload()
    {
        var context = new ControlledContext(); var broker = Substitute.For<ITradeBroker>();
        broker.ReplayObservationContext.Returns(context); broker.AccountAlias.Returns("EMU"); broker.Environment.Returns(BrokerEnvironment.Emulator);
        var snapshot = new BrokerAccountSnapshot("EMU", "USD", 100000, 90000, true, true, 1,
            new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc), []) { SourceSequence = 1 };
        var reads = 0;
        broker.ResynchronizeAccountAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            ValueTask.FromResult(Interlocked.Increment(ref reads) == 1 ? snapshot with { Complete = false, NewRiskAllowed = false } : snapshot));
        var supervisor = Substitute.For<IActorSupervisor>(); supervisor.IsReady.Returns(true);
        var producer = Substitute.For<IJSActorProducer>(); supervisor.GetJSProducer(Arg.Any<ActorMailboxId>()).Returns(producer);
        producer.SendAsync<BrokerAccountSnapshotObservedEvent, BrokerAccountId>(Arg.Any<ActorSubject>(),
            Arg.Any<BrokerAccountSnapshotObservedEvent>(), Arg.Any<CancellationToken>()).Returns(call =>
        { Assert.True(call.Arg<BrokerAccountSnapshotObservedEvent>().Snapshot.Complete); return ValueTask.CompletedTask; });
        await using var bridge = new BrokerAccountObservationBridge(broker, supervisor, NullLogger<BrokerAccountObservationBridge>.Instance, TimeSpan.FromMilliseconds(10));
        await bridge.StartAsync(); await context.Published.Task.WaitAsync(TimeSpan.FromSeconds(5)); await bridge.StopAsync();
        Assert.Equal(2, reads); Assert.Equal(1, context.Confirmations);
    }
}
