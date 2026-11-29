using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NSubstitute;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.RealtimeMailboxes;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class RealtimeInterestRecoveryTests
{
    [RealtimeBrokerTheory]
    [InlineData(RealtimeMailboxStorage.Memory, false, false)]
    [InlineData(RealtimeMailboxStorage.File, false, false)]
    [InlineData(RealtimeMailboxStorage.Memory, true, false)]
    [InlineData(RealtimeMailboxStorage.File, true, false)]
    [InlineData(RealtimeMailboxStorage.Memory, false, true)]
    [InlineData(RealtimeMailboxStorage.File, false, true)]
    [InlineData(RealtimeMailboxStorage.Memory, true, true)]
    [InlineData(RealtimeMailboxStorage.File, true, true)]
    public async Task Lost_interest_recovers_original_order_despite_broker_deduplication_on_retry_or_restart(RealtimeMailboxStorage storage, bool restart, bool batched)
    {
        var root=Root();var options=Options(root,storage);var subject=new ActorSubject(ActorType.Realtime,"LostInterest","1","ES");
        var connection=Connection();var seen=new ConcurrentQueue<string>();
        var held=new TaskCompletionSource<IActorMessage>(TaskCreationOptions.RunContinuationsAsynchronously);var first=0;
        var supervisor=Registry(subject,batched,message=>
        {
            foreach(var child in Children(message)) seen.Enqueue(child.Subject.Verb);
            if(Interlocked.Increment(ref first)==1)held.TrySetResult(message);
            else { Complete(message,true); }
        });
        DurableRealtimeMailboxHub? hub=null;
        await using var manager=new NatsConnectionManager();
        try
        {
            var js=await manager.GetJetStreamContextAsync(connection.Url);
            hub=Hub(options,connection,manager);await hub.StartAsync(supervisor);
            var source=new RealtimeSourcePublication(subject,Guid.NewGuid(),new byte[]{1});
            await hub.CaptureAsync(source);var inFlight=await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var successor=new RealtimeSourcePublication(subject with{Verb="2"},Guid.NewGuid(),new byte[]{2});await hub.CaptureAsync(successor);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while(hub.Metrics.PublishedDestinations<2)await Task.Delay(5,timeout.Token);
            var streamName=Stream(options,subject);var key=RealtimeMailboxCodec.MailboxKey(subject.ThreadId);
            if(restart){await hub.DisposeAsync();hub=null;}
            await js.DeleteConsumerAsync(streamName,"m_"+key,timeout.Token);
            var stream=await js.GetStreamAsync(streamName,cancellationToken:timeout.Token);
            Assert.Equal(StreamConfigRetention.Interest,stream.Info.Config.Retention);
            await stream.RefreshAsync(cancellationToken:timeout.Token);Assert.Equal(0L,stream.Info.State.Messages);
            // Both original bodies must remain recoverable even though Interest
            // removed the broker copies and its deduplication window is live.
            if(hub is not null)Assert.Equal(2,hub.PendingSourceCount);
            Complete(inFlight,false);
            if(restart){hub=Hub(options,connection,manager);await hub.StartAsync(supervisor);}
            while(hub!.PendingSourceCount!=0||seen.Count<3)await Task.Delay(5,timeout.Token);
            Assert.Equal(new[]{"1","1","2"},seen);
            Assert.True((await hub.CaptureAsync(source)).AlreadyCaptured);
            Assert.True((await hub.CaptureAsync(successor)).AlreadyCaptured);
            Assert.Equal(3,seen.Count);
        }
        finally { if(hub is not null)await hub.DisposeAsync();if(held.Task.IsCompletedSuccessfully)held.Task.Result.Dispose();if(Directory.Exists(root))Directory.Delete(root,true); }
    }

    [RealtimeBrokerTheory]
    [InlineData(RealtimeMailboxStorage.Memory, false)]
    [InlineData(RealtimeMailboxStorage.File, false)]
    [InlineData(RealtimeMailboxStorage.Memory, true)]
    [InlineData(RealtimeMailboxStorage.File, true)]
    public async Task Late_broker_copy_after_completed_source_and_restart_never_repeats_handler(RealtimeMailboxStorage storage,bool batched)
    {
        var root=Root();var options=Options(root,storage);var subject=new ActorSubject(ActorType.Realtime,"LateAck","1","ES");
        var connection=Connection();var seen=new ConcurrentQueue<string>();var source=new RealtimeSourcePublication(subject,Guid.NewGuid(),new byte[]{1,2,3});
        var supervisor=Registry(subject,batched,message=>
        {
            foreach(var child in message is IRealtimeBrokerBatch batch?batch.Messages:new[]{message})
            {seen.Enqueue(child.Subject.Verb);((IActorDeliveryCompletion)child).CompleteDeliveryAsync(true).GetAwaiter().GetResult();}
            message.Dispose();
        });
        try
        {
            await using var manager=new NatsConnectionManager();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using(var hub=Hub(options,connection,manager))
            {await hub.StartAsync(supervisor);await hub.CaptureAsync(source);while(hub.PendingSourceCount!=0)await Task.Delay(5,timeout.Token);}
            var js=await manager.GetJetStreamContextAsync(connection.Url);
            var captured=RealtimeMailboxCodec.Capture(source,[subject],options.MaximumPayloadBytes);
            var wireSubject=RealtimeMailboxStreamLayout.Subject(options,subject.ThreadId);
            // An original broker copy surviving a lost ACK is represented by
            // the exact frozen envelope, bypassing only transport deduplication.
            (await js.PublishAsync(wireSubject,RealtimeMailboxCodec.Delivery(captured,subject),serializer:new NatsByteArrayMessageSerializer(),opts:new NatsJSPubOpts{MsgId=Guid.NewGuid().ToString("N")},cancellationToken:timeout.Token)).EnsureSuccess();
            await using(var restarted=Hub(options,connection,manager))
            {
                await restarted.StartAsync(supervisor);
                Assert.True((await restarted.CaptureAsync(source)).AlreadyCaptured);
                await restarted.CaptureAsync(new(subject with{Verb="2"},Guid.NewGuid(),new byte[]{4}));
                while(restarted.PendingSourceCount!=0||restarted.Metrics.AcknowledgedDeliveries<2)await Task.Delay(5,timeout.Token);
                Assert.Equal(new[]{"1","2"},seen);
            }
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    static IEnumerable<IActorMessage> Children(IActorMessage message)=>message is IRealtimeBrokerBatch batch?batch.Messages:new[]{message};
    static void Complete(IActorMessage message,bool succeeded)
    {
        foreach(var child in Children(message))((IActorDeliveryCompletion)child).CompleteDeliveryAsync(succeeded).GetAwaiter().GetResult();
        message.Dispose();
    }
    static string Root()=>Path.Combine(Path.GetTempPath(),"ifm-interest-recovery",Guid.NewGuid().ToString("N"));
    static RealtimeMailboxOptions Options(string root,RealtimeMailboxStorage storage)=>new(){Enabled=true,CapacityQualified=true,Directory=root,Storage=storage,Epoch="interest_"+Guid.NewGuid().ToString("N"),DeliveryConcurrency=2,FailureRedeliveryDelay=TimeSpan.FromMilliseconds(40)};
    static NatsProducerOptions Connection()=>new(){Url=Environment.GetEnvironmentVariable("IFM_TEST_REALTIME_NATS")!};
    static DurableRealtimeMailboxHub Hub(RealtimeMailboxOptions options,NatsProducerOptions connection,NatsConnectionManager manager)=>new(options,connection,manager,NullLogger<DurableRealtimeMailboxHub>.Instance);
    static string Stream(RealtimeMailboxOptions options,ActorSubject subject)=>RealtimeMailboxStreamLayout.Stream(options,subject.ThreadId);
    static IActorSupervisor Registry(ActorSubject subject,bool batched,Action<IActorMessage> receive)
    {
        var supervisor=Substitute.For<IActorSupervisor>();var actor=batched?Substitute.For<IActor,IBatchedRealtimeActor>():Substitute.For<IActor>();
        var mailbox=Substitute.For<IActorMailbox>();var queues=Substitute.For<IActorThreadQueues>();actor.Mailbox.Returns(mailbox);mailbox.ThreadQueues.Returns(queues);
        supervisor.Children.Returns(new Dictionary<ActorMailboxId,IActor>{{subject.ActorId,actor}});supervisor.ActorExists(subject.ActorId).Returns(true);
        supervisor.GetRealtimeRoutes(Arg.Any<ActorTypeId>()).Returns(ImmutableArray<RealtimeActorRoute>.Empty);
        queues.TryAdmitAsync(Arg.Any<IActorMessage>(),Arg.Any<ActorSubject>(),Arg.Any<CancellationToken>()).Returns(call=>{receive(call.Arg<IActorMessage>());return ValueTask.FromResult(ActorAdmissionResult.AcceptedResult);});
        return supervisor;
    }
}
