using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.Trade.UnitTests.RealtimeDelivery;

public sealed class BrokerObservationReplayScopeTests
{
    sealed class Context(Func<Guid, bool> cursorConfirmed) : IBrokerObservationReplayContext
    {
        internal readonly AsyncLocal<Guid?> Current = new();
        internal readonly ConcurrentQueue<Guid> Confirmed = new();
        public IDisposable EnterOrder(Guid id) { Current.Value = id; return new Scope(this); }
        public void ConfirmOrderPublished(Guid id)
        { Assert.Null(Current.Value); Assert.True(cursorConfirmed(id)); Confirmed.Enqueue(id); }
        public IDisposable? EnterAccountSnapshot(long generation, long sourceSequence) => throw new InvalidOperationException("Unexpected account scope.");
        public void ConfirmAccountSnapshotPublished(long generation, long sourceSequence) => throw new InvalidOperationException("Unexpected account publication.");
        sealed class Scope(Context owner) : IDisposable { public void Dispose() => owner.Current.Value = null; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Actual_order_bridge_keeps_context_through_send_and_cursor_save_and_releases_after_both(bool retry)
    {
        var path = Path.Combine(Path.GetTempPath(), "ifm-replay-broker-scope", Guid.NewGuid().ToString("N"), "ledger.json");
        await using var state = new BrokerObservationDeliveryFixture(path);
        var context = new Context(id =>
        {
            var checkpoint = state.Real.Checkpoints.Load()!;
            var index = Array.FindIndex(checkpoint.Observations, fact => fact.ObservationId == id);
            return index >= 0 && checkpoint.PublishedOrderObservationCount > index;
        });
        var broker = Substitute.For<ITradeBroker>();
        broker.ReplayObservationContext.Returns(context); broker.HasRecoverableOrderObservations.Returns(true);
        broker.ObserveOrdersAsync(Arg.Any<CancellationToken>()).Returns(call => state.Real.Broker.ObserveOrdersAsync(call.Arg<CancellationToken>()));
        broker.AcknowledgeOrderObservationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            Assert.Equal(call.Arg<Guid>(), context.Current.Value);
            return state.Real.Broker.AcknowledgeOrderObservationAsync(call.Arg<Guid>(), call.Arg<CancellationToken>());
        });
        var failures = 0;
        state.Publish = async (value, _) =>
        {
            Assert.Equal(value.Observation.ObservationId, context.Current.Value);
            await Task.Yield(); Assert.Equal(value.Observation.ObservationId, context.Current.Value);
            if (retry && Interlocked.Increment(ref failures) == 1) throw new IOException("Controlled publication retry.");
        };
        await using var bridge = new BrokerOrderObservationBridge(broker, state.Supervisor, NullLogger<BrokerOrderObservationBridge>.Instance);
        await bridge.StartAsync(); await state.WaitForCursor(); await bridge.StopAsync();
        var facts = state.Real.Checkpoints.Load()!.Observations.Where(value => value.Kind !=
            TomasAI.IFM.Framework.TradeBroker.Contracts.FrameworkObservationKind.AccountSnapshot).ToArray();
        Assert.Equal(facts.Select(value => value.ObservationId), context.Confirmed);
        Assert.Null(context.Current.Value);
    }
}
