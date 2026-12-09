using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests.NatsJSDurableQueue;

public sealed class ReplayQueueWorkTests
{
    sealed class Tracker : IReplayDurableEffectTracker, IReplayStagedEffect
    {
        internal readonly AsyncLocal<bool> InScope = new();
        internal int Prepared, Claims, Committed, Dispatched;
        string? identity, hash;
        MessageOrigin? origin;
        public IReplayStagedEffect PrepareEffect(MessageOrigin? value, string id, string payloadHash)
        { origin = value; identity = id; hash = payloadHash; Interlocked.Increment(ref Prepared); return this; }
        public IReplayStagedEffect ClaimCommittedEffect(MessageOrigin? value, string id, string payloadHash)
        {
            Assert.Equal(origin, value); Assert.Equal(identity, id); Assert.Equal(hash, payloadHash);
            Assert.Equal(1, Prepared); Interlocked.Increment(ref Claims); return this;
        }
        public void ConfirmCommitted() => Interlocked.Increment(ref Committed);
        public void ConfirmRolledBack() => throw new InvalidOperationException("Unexpected rollback.");
        public void ConfirmDispatched() => Interlocked.Increment(ref Dispatched);
        public IDisposable EnterDispatchContext() { InScope.Value = true; return new Scope(this); }
        sealed class Scope(Tracker owner) : IDisposable { public void Dispose() => owner.InScope.Value = false; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deferred_projection_keeps_work_and_original_identity_until_successful_queue_ACK(bool retry)
    {
        var transport = new FakeNatsJSDurableQueueTransport(); var tracker = new Tracker();
        await using var queue = new NatsJSDurableReplayQueue(transport, TimeSpan.FromSeconds(10), tracker);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await queue.DequeueAsync("causal", async _ =>
        {
            Assert.True(tracker.InScope.Value);
            if (Interlocked.Increment(ref calls) == 1 && retry) throw new IOException("Move original work to replay.");
            entered.TrySetResult(); await release.Task;
            Assert.True(tracker.InScope.Value);
            return EventProjectorDeliveryResult.Completed;
        });
        await queue.StartAsync("causal", TimeSpan.FromMilliseconds(10));
        try
        {
            await queue.EnqueueAsync("causal", SampleData.Event("causal"));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, tracker.Prepared); Assert.Equal(1, tracker.Committed); Assert.Equal(0, tracker.Dispatched);
            Assert.False(tracker.InScope.Value);
            release.TrySetResult();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (Volatile.Read(ref tracker.Dispatched) == 0) await Task.Delay(1, deadline.Token);
            Assert.Equal(1, tracker.Dispatched); Assert.Equal(retry ? 2 : 1, calls);
            Assert.Equal(retry ? 2 : 1, tracker.Claims);
            var state = transport.Queues["causal"];
            Assert.Equal(1, retry ? state.LastReplayMessage!.AckCount : state.LastProcessMessage!.AckCount);
        }
        finally { release.TrySetResult(); }
    }
}
