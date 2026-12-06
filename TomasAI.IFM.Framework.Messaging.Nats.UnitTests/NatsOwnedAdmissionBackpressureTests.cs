using NSubstitute;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class NatsOwnedAdmissionBackpressureTests
{
    [Theory]
    [InlineData(ActorAdmissionReason.MailboxLimit)]
    [InlineData(ActorAdmissionReason.GlobalMessageLimit)]
    [InlineData(ActorAdmissionReason.GlobalByteLimit)]
    [InlineData(ActorAdmissionReason.ActorTypeMessageLimit)]
    [InlineData(ActorAdmissionReason.ActorTypeByteLimit)]
    public async Task Owned_event_waits_for_capacity_without_disposal_or_premature_delivery_completion(ActorAdmissionReason reason)
    {
        var queues = Substitute.For<IActorThreadQueues>(); var message = Substitute.For<IActorMessage, IActorDeliveryCompletion>();
        var subject = new ActorSubject(ActorType.Event, "Test", "Fact", "one");
        queues.TryAdmitAsync(message, subject, Arg.Any<CancellationToken>()).Returns(
            ValueTask.FromResult(ActorAdmissionResult.Rejected(reason)), ValueTask.FromResult(ActorAdmissionResult.AcceptedResult));
        Assert.True((await NatsJetStreamActorConsumer.AdmitOwnedAsync(queues, message, subject, default)).Accepted);
        await queues.Received(2).TryAdmitAsync(message, subject, Arg.Any<CancellationToken>());
        message.DidNotReceive().Dispose();
        await ((IActorDeliveryCompletion)message).DidNotReceive().CompleteDeliveryAsync(Arg.Any<bool>());
    }

    [Theory]
    [InlineData(ActorAdmissionReason.Stopping)]
    [InlineData(ActorAdmissionReason.PayloadTooLarge)]
    public async Task Non_capacity_rejection_is_returned_without_a_retry_loop(ActorAdmissionReason reason)
    {
        var queues = Substitute.For<IActorThreadQueues>(); var message = Substitute.For<IActorMessage>();
        var subject = new ActorSubject(ActorType.Event, "Test", "Fact", "one");
        queues.TryAdmitAsync(message, subject, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult(ActorAdmissionResult.Rejected(reason)));
        Assert.Equal(reason, (await NatsJetStreamActorConsumer.AdmitOwnedAsync(queues, message, subject, default)).Reason);
        await queues.Received(1).TryAdmitAsync(message, subject, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shutdown_cancels_a_waiting_mailbox_admission_and_returns_ownership_for_negative_acknowledgement()
    {
        var queues = Substitute.For<IActorThreadQueues>(); var message = Substitute.For<IActorMessage>();
        var subject = new ActorSubject(ActorType.Event, "Test", "Fact", "one");
        using var stop = new CancellationTokenSource(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async ValueTask<ActorAdmissionResult> Wait(CancellationToken token)
        { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return ActorAdmissionResult.AcceptedResult; }
        queues.TryAdmitAsync(message, subject, Arg.Any<CancellationToken>()).Returns(call => Wait(call.Arg<CancellationToken>()));
        var pending = NatsJetStreamActorConsumer.AdmitOwnedAsync(queues, message, subject, stop.Token).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)); stop.Cancel();
        Assert.Equal(ActorAdmissionReason.Stopping, (await pending.WaitAsync(TimeSpan.FromSeconds(2))).Reason);
        message.DidNotReceive().Dispose();
    }
}
