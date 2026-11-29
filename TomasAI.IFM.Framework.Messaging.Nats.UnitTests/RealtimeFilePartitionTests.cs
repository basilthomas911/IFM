using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NSubstitute;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.RealtimeMailboxes;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class RealtimeFilePartitionTests
{
    [RealtimeBrokerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lost_partition_retries_in_order_without_resetting_other_partitions(bool batched)
    {
        var root=Root();var options=Options(root);var subjects=Enumerable.Range(0,RealtimeMailboxOptions.FileStreamPartitions).Select(part=>Enumerable.Range(0,1000)
            .Select(i=>new ActorSubject(ActorType.Realtime,"PartitionOwner","1","ES"+i))
            .First(x=>RealtimeMailboxStreamLayout.Partition(options,RealtimeMailboxCodec.MailboxKey(x.ThreadId))==part)).ToArray();
        var held=new TaskCompletionSource<IActorMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var heldOnce=0;var effects=new ConcurrentQueue<string>();var versions=new ConcurrentDictionary<string,int>();
        var supervisor=Registry(subjects[0],batched,message=>
        {
            if(message.Subject.ThreadId==subjects[0].ThreadId&&Interlocked.CompareExchange(ref heldOnce,1,0)==0){held.TrySetResult(message);return;}
            foreach(var child in Children(message)){effects.Enqueue(child.Subject.EntityId+":"+child.Subject.Verb);((IActorDeliveryCompletion)child).CompleteDeliveryAsync(true).GetAwaiter().GetResult();}
            message.Dispose();
        });
        var sources=subjects.Select(x=>new RealtimeSourcePublication(x,Guid.NewGuid(),new byte[]{1})).ToArray();
        try
        {
            await using var manager=new NatsConnectionManager();await using var hub=Hub(options,manager);
            hub.BeforePhysicalSettlementAsync=(identity,_,_,version,_)=>{versions[identity.EntityId]=version;return ValueTask.CompletedTask;};
            await hub.StartAsync(supervisor);await hub.CaptureBatchAsync(sources);
            var inFlight=await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while(effects.Count<subjects.Length-1||hub.PendingSourceCount!=1)await Task.Delay(5,timeout.Token);
            var js=await manager.GetJetStreamContextAsync(Connection().Url);
            await js.DeleteStreamAsync(RealtimeMailboxStreamLayout.Stream(options,subjects[0].ThreadId),timeout.Token);
            foreach(var child in Children(inFlight))await ((IActorDeliveryCompletion)child).CompleteDeliveryAsync(false);inFlight.Dispose();
            while(hub.PendingSourceCount!=0||effects.Count!=subjects.Length)await Task.Delay(5,timeout.Token);
            await hub.CaptureBatchAsync(subjects.Select(x=>new RealtimeSourcePublication(x with{Verb="2"},Guid.NewGuid(),new byte[]{2})).ToArray());
            while(hub.PendingSourceCount!=0||effects.Count!=subjects.Length*2)await Task.Delay(5,timeout.Token);
            foreach(var subject in subjects)Assert.Equal(new[]{subject.EntityId+":1",subject.EntityId+":2"},effects.Where(x=>x.StartsWith(subject.EntityId+":",StringComparison.Ordinal)));
            Assert.True(versions[subjects[0].EntityId]>0);
            foreach(var subject in subjects.Skip(1))Assert.Equal(0,versions[subject.EntityId]);
            Assert.All(await hub.CaptureBatchAsync(sources),receipt=>Assert.True(receipt.AlreadyCaptured));
            Assert.Equal(subjects.Length*2,effects.Count);
        }
        finally{if(held.Task.IsCompletedSuccessfully)held.Task.Result.Dispose();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [RealtimeBrokerTheory]
    [InlineData(StreamConfigRetention.Workqueue)]
    [InlineData(StreamConfigRetention.Interest)]
    public async Task Legacy_actor_layout_is_preserved_and_broker_refuses_overlapping_partitions(StreamConfigRetention retention)
    {
        var root=Root();var options=Options(root);var subject=new ActorSubject(ActorType.Realtime,"MixedOwner","1","ES");
        var source=RealtimeMailboxCodec.Capture(new(subject,Guid.NewGuid(),new byte[]{1}),[subject],1024);
        try
        {
            await using(var journal=new RealtimeSourceOutbox(options))await journal.CaptureAsync(source,default);
            await using var manager=new NatsConnectionManager();var js=await manager.GetJetStreamContextAsync(Connection().Url);
            var owner=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName+"|"+Path.GetFullPath(root).ToUpperInvariant())));
            StreamConfig Config(int partition)=>new(RealtimeMailboxStreamLayout.ActorStream(options,subject.Name,partition),[options.StreamPrefix+"."+options.Epoch+"."+RealtimeMailboxCodec.ActorKey(subject.Name)+(partition<0?"":".s"+partition)+".>"])
                {Storage=StreamConfigStorage.File,Retention=retention,Discard=StreamConfigDiscard.New,DiscardNewPerSubject=true,MaxMsgsPerSubject=options.MaximumMessagesPerMailbox,MaxBytes=options.MaximumActorBytes/(partition<0?1:RealtimeMailboxOptions.FileStreamPartitions),MaxMsgSize=options.MaximumPayloadBytes+65536,NumReplicas=1,Description="IFM realtime source owner "+owner};
            await js.CreateStreamAsync(Config(-1));
            await Assert.ThrowsAsync<NatsJSApiException>(async()=>await js.CreateStreamAsync(Config(0)));
            var seen=0;
            await using(var hub=Hub(options,manager))
            {
                await hub.StartAsync(Registry(subject,false,message=>
                {
                    Interlocked.Increment(ref seen);((IActorDeliveryCompletion)message).CompleteDeliveryAsync(true).GetAwaiter().GetResult();message.Dispose();
                }));
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while(hub.PendingSourceCount!=0||seen!=1)await Task.Delay(5,timeout.Token);
            }
            var legacy=await js.GetStreamAsync(RealtimeMailboxStreamLayout.ActorStream(options,subject.Name));
            Assert.Equal(retention,legacy.Info.Config.Retention);Assert.Equal(options.MaximumActorBytes,legacy.Info.Config.MaxBytes);
            var missing=await Assert.ThrowsAsync<NatsJSApiException>(async()=>await js.GetStreamAsync(RealtimeMailboxStreamLayout.ActorStream(options,subject.Name,0)));
            Assert.Equal(404,missing.Error.Code);
            await using var retained=new RealtimeSourceOutbox(options);Assert.Empty(retained.Pending());Assert.True((await retained.CaptureAsync(source,default)).AlreadyCaptured);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    static string Root()=>Path.Combine(Path.GetTempPath(),"ifm-file-partitions",Guid.NewGuid().ToString("N"));
    static RealtimeMailboxOptions Options(string root)=>new(){Enabled=true,CapacityQualified=true,Storage=RealtimeMailboxStorage.File,Directory=root,Epoch="parts_"+Guid.NewGuid().ToString("N"),DeliveryConcurrency=4,FailureRedeliveryDelay=TimeSpan.FromMilliseconds(40)};
    static NatsProducerOptions Connection()=>new(){Url=Environment.GetEnvironmentVariable("IFM_TEST_REALTIME_NATS")!};
    static DurableRealtimeMailboxHub Hub(RealtimeMailboxOptions options,NatsConnectionManager manager)=>new(options,Connection(),manager,NullLogger<DurableRealtimeMailboxHub>.Instance);
    static IEnumerable<IActorMessage> Children(IActorMessage message)=>message is IRealtimeBrokerBatch batch?batch.Messages:new[]{message};
    static IActorSupervisor Registry(ActorSubject subject,bool batched,Action<IActorMessage> receive)
    {
        var supervisor=Substitute.For<IActorSupervisor>();var actor=batched?Substitute.For<IActor,IBatchedRealtimeActor>():Substitute.For<IActor>();
        var mailbox=Substitute.For<IActorMailbox>();var queues=Substitute.For<IActorThreadQueues>();actor.Mailbox.Returns(mailbox);mailbox.ThreadQueues.Returns(queues);
        supervisor.Children.Returns(new Dictionary<ActorMailboxId,IActor>{{subject.ActorId,actor}});supervisor.ActorExists(subject.ActorId).Returns(true);
        supervisor.GetRealtimeRoutes(Arg.Any<ActorTypeId>()).Returns(ImmutableArray<RealtimeActorRoute>.Empty);
        queues.TryAdmitAsync(Arg.Any<IActorMessage>(),Arg.Any<ActorSubject>(),Arg.Any<CancellationToken>()).Returns(call=>{receive(call.Arg<IActorMessage>());return ValueTask.FromResult(ActorAdmissionResult.AcceptedResult);});return supervisor;
    }
}
