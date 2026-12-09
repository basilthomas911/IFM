using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class ReplayFanoutAcknowledgementTests
{
    sealed class Arrival : IReplayArrivalWork
    {
        internal int Confirmations;
        public void ConfirmAdmitted() => Interlocked.Increment(ref Confirmations);
    }

    [Fact]
    public async Task Arrival_remains_pending_until_all_branches_and_real_ACK_complete()
    {
        var arrival = new Arrival();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivery = new EventFanoutDelivery(2, async () => { entered.SetResult(); await release.Task; },
            () => throw new InvalidOperationException("Unexpected NAK"), replayArrival: arrival);
        await delivery.CompleteHandoffAsync(true);
        Assert.Equal(0, arrival.Confirmations);
        var pending = delivery.CompleteHandoffAsync(true).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, arrival.Confirmations);
        release.SetResult(); await pending;
        Assert.Equal(1, arrival.Confirmations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_handoff_or_failed_ACK_cannot_release_arrival(bool failedHandoff)
    {
        var arrival = new Arrival(); var naks = 0;
        var delivery = new EventFanoutDelivery(1, () => ValueTask.FromException(new IOException("Injected ACK failure")),
            () => { naks++; return ValueTask.CompletedTask; }, replayArrival: arrival);
        if (failedHandoff) await delivery.CompleteHandoffAsync(false);
        else await Assert.ThrowsAsync<IOException>(() => delivery.CompleteHandoffAsync(true).AsTask());
        Assert.Equal(0, arrival.Confirmations); Assert.Equal(failedHandoff ? 1 : 0, naks);
    }
}
