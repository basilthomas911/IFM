using System.Buffers;
using System.Security.Cryptography;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Event;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual bar Event actor/handler, MessagePack wire and replay registry.
/// Transport admission is substituted; no real NATS/Scylla or historical trading
/// qualification is claimed by these failure/retry mechanics tests.</summary>
public sealed class ReplayBarPublicationIdentityTests
{
    static readonly DateTimeOffset At=new(2026,11,4,14,31,0,TimeSpan.Zero);
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualBrokerBatchSkipsOnlyCompletedMembersAndSettlesEveryOriginal(bool allCompleted)
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        var actual=new RealtimeMailboxSafetyFixture.Handler();
        var a=RealtimeMailboxSafetyFixture.Trade(1);var b=RealtimeMailboxSafetyFixture.Trade(2);
        var partition=actual.Context.Accumulators.Resolve(a.EntityId.ContractId,a.EntityId.ValueDate).Format();
        var target=new ActorSubject(ActorType.Realtime,actual.Actor.Id.Name,a.Subject.Verb,partition);
        var wires=new[]{Wire(a),Wire(b)};var inputs=new[]{a,b};var origins=new MessageOrigin[2];
        using(registry.EnterRoot(root))
            for(var i=0;i<2;i++){origins[i]=MessageOrigins.Capture(inputs[i],clock);registry.PreparePublication(origins[i],inputs[i].Subject,Sha(wires[i]))!.ConfirmPublished();}
        var supervisor=Substitute.For<IActorSupervisor>();var container=Substitute.For<IContainerInstance>();
        container.Resolve<IActorThreadQueue>().Returns(_=>new ActorThreadQueueV2(16));supervisor.Container.Returns(container);
        supervisor.GetJSProducer(Arg.Any<ActorMailboxId>()).Returns(Substitute.For<IJSActorProducer>());
        await using var pool=new ActorThreadPoolV2(supervisor,NullLogger.Instance,messageOriginScope:registry);pool.Initialize(1);supervisor.ThreadPool.Returns(pool);
        supervisor.GetThread(Arg.Any<ActorThreadId>()).Returns(call=>pool.GetThread(call.Arg<ActorThreadId>()));
        supervisor.GetThreadAsync(Arg.Any<ActorThreadId>(),Arg.Any<CancellationToken>()).Returns(call=>pool.GetThreadAsync(call.Arg<ActorThreadId>(),call.Arg<CancellationToken>()));
        // The scheduling proxy records the exact subset; actual selected bar handler
        // processes it, so accumulator deduplication cannot disguise wrong dispatch.
        var actorId=actual.Actor.Id;
        var actor=Substitute.For<IActor,IBatchedRealtimeActor>();actor.Id.Returns(actorId);actor.IsRunning.Returns(true);
        var mailbox=new ActorMailbox(supervisor,actor.Id);actor.Mailbox.Returns(mailbox);
        supervisor.Children.Returns(new Dictionary<ActorMailboxId,IActor>{{actorId,actor}});
        var calls=new List<IActorMessage[]>();
        ((IBatchedRealtimeActor)actor).HandleBatchAsync(Arg.Any<IReadOnlyList<IActorMessage>>(),Arg.Any<ActorThreadId>(),Arg.Any<CancellationToken>())
            .Returns(call=>
            {
                var messages=call.Arg<IReadOnlyList<IActorMessage>>();calls.Add(messages.ToArray());
                // A mixed batch must bind its pending member, never the completed
                // prefix: actual downstream registration must retain a live parent.
                var child=MessageOrigins.Capture(new object(),clock);var hash=new string('c',64);
                registry.PreparePublication(child,target,hash)!.ConfirmPublished();
                registry.AdmitPublication(child,target,hash,[])!.ConfirmAdmitted();
                return actual.Actor.HandleBatchAsync(messages,call.Arg<ActorThreadId>(),call.Arg<CancellationToken>());
            });
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var initial=allCompleted?new[]{Create(0),Create(1)}:new[]{Create(0)};
        await Deliver(initial);foreach(var message in initial)Assert.True(await message.Settled.Task);
        var before=calls.Count;var duplicateA=Create(0);var second=Create(1);
        await Deliver([duplicateA,second]);
        foreach(var message in new[]{duplicateA,second}){Assert.True(await message.Settled.Task);Assert.Equal(1,message.Disposals);}
        Assert.Equal(0,duplicateA.Decodes);
        if(allCompleted){Assert.Equal(before,calls.Count);Assert.Equal(0,second.Decodes);}
        else{Assert.Equal(before+1,calls.Count);Assert.Same(second,Assert.Single(calls[^1]));Assert.Equal(1,second.Decodes);}
        await barrier.WaitForChildrenAsync(root,deadline.Token);Assert.Equal(1,barrier.OutstandingCount);
        Assert.Single(actual.Persisted);Assert.Equal(At,clock.GetUtcNow());
        Assert.Throws<InvalidOperationException>(()=>registry.AdmitPublication(origins[0],a.Subject,new('a',64),[target]));
        Assert.Throws<InvalidOperationException>(()=>registry.AdmitPublication(origins[0],a.Subject,Sha(wires[0]),[target,a.Subject]));
        var foreign=new MessageOrigin(origins[0].OriginatedAtUtc,origins[0].ClockDomainId,origins[0].RunId,
            Guid.NewGuid(),origins[0].CausationId,origins[0].ReplayFrameId,origins[0].ReplayMessageId);
        Assert.Throws<InvalidOperationException>(()=>registry.Enter(new Message(wires[0],foreign,target,a.Subject)));
        root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(deadline.Token);
        Assert.Throws<InvalidOperationException>(()=>registry.EnterBatch([duplicateA,second]));
        Message Create(int index)
        {
            registry.AdmitPublication(origins[index],inputs[index].Subject,Sha(wires[index]),[target])!.ConfirmAdmitted();
            return new(wires[index],origins[index],target,inputs[index].Subject);
        }
        async Task Deliver(Message[] children)
        {
            var wrapper=new BrokerBatch(children);Assert.True(await mailbox.ThreadQueues.WriteAsync(wrapper));
            await wrapper.Disposed.Task.WaitAsync(deadline.Token);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealActorThreadSettlesSuccessfulDuplicatesWithoutReenteringTheTerminalHandler(bool failFirst)
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        var source=Source();var bytes=Wire(source);MessageOrigin origin;
        using(registry.EnterRoot(root)){origin=MessageOrigins.Capture(source,clock);registry.PreparePublication(origin,source.Subject,Sha(bytes))!.ConfirmPublished();}
        var context=Context(clock);var actor=new FuturesTradeSessionBarSignalEventActor(context);var emitted=0;
        context.SendAsync<FuturesTradeSessionBarClosedRealtimeEvent,FuturesTradeSessionBarEntityId>(Arg.Any<FuturesTradeSessionBarClosedRealtimeEvent>())
            .Returns(call=>
            {
                var value=call.Arg<FuturesTradeSessionBarClosedRealtimeEvent>();emitted++;
                var wire=Wire(value);var derived=MessageOrigins.ForPublication(value,clock)!;
                var publication=registry.PreparePublication(derived,value.Subject,Sha(wire))!;
                if(failFirst&&emitted==1)return ValueTask.FromException(new IOException("Controlled first send failure"));
                publication.ConfirmPublished();registry.AdmitPublication(derived,value.Subject,Sha(wire),[])!.ConfirmAdmitted();return ValueTask.CompletedTask;
            });
        var supervisor=Substitute.For<IActorSupervisor>();var container=Substitute.For<IContainerInstance>();
        container.Resolve<IActorThreadQueue>().Returns(_=>new ActorThreadQueueV2(16));supervisor.Container.Returns(container);
        supervisor.GetJSProducer(Arg.Any<ActorMailboxId>()).Returns(Substitute.For<IJSActorProducer>());
        await using var pool=new ActorThreadPoolV2(supervisor,NullLogger.Instance,messageOriginScope:registry);pool.Initialize(1);supervisor.ThreadPool.Returns(pool);
        supervisor.GetThread(Arg.Any<ActorThreadId>()).Returns(call=>pool.GetThread(call.Arg<ActorThreadId>()));
        supervisor.GetThreadAsync(Arg.Any<ActorThreadId>(),Arg.Any<CancellationToken>()).Returns(call=>pool.GetThreadAsync(call.Arg<ActorThreadId>(),call.Arg<CancellationToken>()));
        var mailbox=new ActorMailbox(supervisor,actor.Id);supervisor.CreateMailbox(actor.Id).Returns(mailbox);
        supervisor.Children.Returns(new Dictionary<ActorMailboxId,IActor>{{actor.Id,actor}});await actor.StartAsync(supervisor);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var first=await Deliver();Assert.Equal(!failFirst,await first.Settled.Task);Assert.Equal(1,first.Decodes);
            if(failFirst){Assert.True(barrier.OutstandingCount>1);var retry=await Deliver();Assert.True(await retry.Settled.Task);Assert.Equal(1,retry.Decodes);}
            await barrier.WaitForChildrenAsync(root,deadline.Token);var before=emitted;
            var duplicate=await Deliver();Assert.True(await duplicate.Settled.Task);Assert.Equal(0,duplicate.Decodes);
            await barrier.WaitForChildrenAsync(root,deadline.Token);Assert.Equal(before,emitted);Assert.Equal(1,duplicate.Disposals);
            Assert.Equal(1,barrier.OutstandingCount);Assert.Equal(At,clock.GetUtcNow());
            Assert.Throws<InvalidOperationException>(()=>registry.AdmitPublication(origin,source.Subject,new('a',64),[source.Subject]));
            Assert.Throws<InvalidOperationException>(()=>registry.AdmitPublication(origin,source.Subject,Sha(bytes),
                [source.Subject,new(ActorType.Event,"ChangedConsumer","PublishedComplete","other")]));
            root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(deadline.Token);
        }
        finally{await actor.StopAsync();}
        async Task<Message> Deliver()
        {
            registry.AdmitPublication(origin,source.Subject,Sha(bytes),[source.Subject])!.ConfirmAdmitted();
            var message=new Message(bytes,origin,source.Subject);Assert.True(await mailbox.ThreadQueues.WriteAsync(message));
            await message.Disposed.Task.WaitAsync(deadline.Token);return message;
        }
    }
    [Fact]
    public void SharedDerivationPreservesUnassociatedVersusExplicitUnknownOrigins()
    {
        var unassociated=MessageOrigins.DerivePublication(new object(),new object(),"Legacy.Role.v1");
        var captured=MessageOrigins.ForPublication(unassociated,TimeProvider.System);
        Assert.NotNull(captured);Assert.Equal("system",captured.ClockDomainId);
        var unknown=MessageOrigins.Restore(new object(),null);
        var forwarded=MessageOrigins.DerivePublication(unknown,new object(),"Legacy.Role.v1");
        Assert.Null(MessageOrigins.ForPublication(forwarded,TimeProvider.System));
    }
    [Fact]
    public void DerivationTupleRejectsControlCharactersRatherThanAliasingRolesAndChildren()
    {
        var source=new object();
        Assert.Throws<ArgumentOutOfRangeException>(()=>MessageOrigins.DerivePublication(source,new object(),"a\nb","c"));
        Assert.Throws<ArgumentException>(()=>MessageOrigins.DerivePublication(source,new object(),"a","b\nc"));
    }
    [Fact]
    public async Task TerminalToClosedUsesDistinctStableIdentityAndFailedSendDoesNotAcknowledgeItsDelivery()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        var source=Source();MessageOrigin origin;var original=Wire(source);
        using(registry.EnterRoot(root))
        {
            origin=MessageOrigins.Capture(source,clock);
            registry.PreparePublication(origin,source.Subject,Sha(original))!.ConfirmPublished();
        }
        registry.AdmitPublication(origin,source.Subject,Sha(original),[source.Subject])!.ConfirmAdmitted();
        var context=Context(clock);var actor=new FuturesTradeSessionBarSignalEventActor(context);
        var emitted=new List<FuturesTradeSessionBarClosedRealtimeEvent>();var bodies=new List<byte[]>();
        context.SendAsync<FuturesTradeSessionBarClosedRealtimeEvent,FuturesTradeSessionBarEntityId>(Arg.Any<FuturesTradeSessionBarClosedRealtimeEvent>())
            .Returns(call=>Send(call.Arg<FuturesTradeSessionBarClosedRealtimeEvent>()));
        await Assert.ThrowsAsync<IOException>(()=>Deliver());
        Assert.True(barrier.OutstandingCount>1);Assert.Equal(At,clock.GetUtcNow());
        await Deliver();
        Assert.Equal(2,emitted.Count);Assert.Equal(bodies[0],bodies[1]);
        var child=MessageOrigins.Get(emitted[0])!;
        Assert.NotEqual(origin.ReplayMessageId,child.ReplayMessageId);
        Assert.Equal(origin.ReplayMessageId,child.CausationId);
        Assert.Equal(origin.ReplayFrameId,child.ReplayFrameId);Assert.Equal(origin.Generation,child.Generation);
        Assert.Equal(origin.OriginatedAtUtc,child.OriginatedAtUtc);Assert.Equal(child,MessageOrigins.Get(emitted[1]));
        Assert.All(emitted,value=>Assert.Equal(source.ReceivedOn,value.ReceivedOn));
        Assert.Equal(original,Wire(source));Assert.Equal(origin,MessageOrigins.Get(source));
        Assert.Equal(1,barrier.OutstandingCount);root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        async ValueTask Send(FuturesTradeSessionBarClosedRealtimeEvent value)
        {
            emitted.Add(value);var bytes=Wire(value);bodies.Add(bytes);
            var derived=MessageOrigins.ForPublication(value,clock)!;
            var work=registry.PreparePublication(derived,value.Subject,Sha(bytes))!;
            if(emitted.Count==1)throw new IOException("Controlled accepted publication acknowledgement lost");
            work.ConfirmPublished();var target=new ActorSubject(ActorType.Realtime,"ActualBarConsumer","Closed",value.EntityId.Format());
            registry.AdmitPublication(derived,value.Subject,Sha(bytes),[target])!.ConfirmAdmitted();
            registry.CompleteProcessing(new Message(bytes,derived,target),true);
            await ValueTask.CompletedTask;
        }
        async Task Deliver()
        {
            var message=new Message(original,origin,source.Subject);
            using(registry.Enter(message))
            {
                try{await actor.HandleMessageAsync(message);registry.CompleteProcessing(message,true);}
                catch{registry.CompleteProcessing(message,false);throw;}
            }
        }
    }

    [Fact]
    public void SameRoleAndChildKeepsIdentitySoChangedWireIsRejectedWhileOtherChildIsDistinct()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        using var scope=registry.EnterRoot(root);var parent=new object();var before=MessageOrigins.Capture(parent,clock);
        var first=MessageOrigins.DerivePublication(parent,new object(),"StableRole.v1","child-a");
        var retry=MessageOrigins.DerivePublication(parent,new object(),"StableRole.v1","child-a");
        var other=MessageOrigins.DerivePublication(parent,new object(),"StableRole.v1","child-b");
        var subject=new ActorSubject(ActorType.Realtime,"Derived","Changed","same");
        registry.PreparePublication(MessageOrigins.Get(first),subject,new('a',64));
        Assert.Equal(MessageOrigins.Get(first),MessageOrigins.Get(retry));Assert.NotEqual(before,MessageOrigins.Get(first));
        Assert.NotEqual(MessageOrigins.Get(first),MessageOrigins.Get(other));
        Assert.Throws<InvalidOperationException>(()=>registry.PreparePublication(MessageOrigins.Get(retry),subject,new('b',64)));
        registry.PreparePublication(MessageOrigins.Get(other),subject,new('a',64));
    }

    [Fact]
    public async Task ActualClosedPayloadDriftKeepsDerivedIdentityAndFailsTheOriginalWireGuard()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var root=barrier.BeginFrame(id,1);
        using var scope=registry.EnterRoot(root);var source=Source();MessageOrigins.Capture(source,clock);
        var originalSource=Wire(source);var context=Context(clock);FuturesTradeSessionBarClosedRealtimeEvent? first=null;
        context.SendAsync<FuturesTradeSessionBarClosedRealtimeEvent,FuturesTradeSessionBarEntityId>(Arg.Any<FuturesTradeSessionBarClosedRealtimeEvent>())
            .Returns(call=>{first=call.Arg<FuturesTradeSessionBarClosedRealtimeEvent>();return ValueTask.CompletedTask;});
        await source.ExecuteAsync(context,NullLogger<FuturesTradeSessionBarSignalEventActor>.Instance);
        Assert.NotNull(first);var changed=MessageOrigins.DerivePublication(source,
            first with{Observation=first.Observation with{Close=first.Observation.Close+.25m}},"FuturesTradeSessionBar.PersistedToClosed.v1");
        var originalWire=Wire(first);var changedWire=Wire(changed);
        Assert.NotEqual(Sha(originalWire),Sha(changedWire));Assert.Equal(MessageOrigins.Get(first),MessageOrigins.Get(changed));
        registry.PreparePublication(MessageOrigins.Get(first),first.Subject,Sha(originalWire));
        Assert.Throws<InvalidOperationException>(()=>registry.PreparePublication(MessageOrigins.Get(changed),changed.Subject,Sha(changedWire)));
        Assert.Equal(originalSource,Wire(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DevelopmentAndUnknownLegacyOriginsKeepExistingWireAndFailurePolicy(bool known)
    {
        var source=Source();MessageOrigin? original=known?new(At,"original-development"):null;
        MessageOrigins.Restore(source,original);var context=Context(TimeProvider.System);
        var seen=new List<FuturesTradeSessionBarClosedRealtimeEvent>();
        context.SendAsync<FuturesTradeSessionBarClosedRealtimeEvent,FuturesTradeSessionBarEntityId>(Arg.Any<FuturesTradeSessionBarClosedRealtimeEvent>())
            .Returns(call=>{seen.Add(call.Arg<FuturesTradeSessionBarClosedRealtimeEvent>());return ValueTask.FromException(new IOException("controlled legacy failure"));});
        var actor=new FuturesTradeSessionBarSignalEventActor(context);
        await actor.HandleMessageAsync(new Message(Wire(source),original,source.Subject));
        await actor.HandleMessageAsync(new Message(Wire(source),original,source.Subject));
        Assert.Equal(2,seen.Count);Assert.Equal(Wire(seen[0]),Wire(seen[1]));
        Assert.All(seen,value=>{Assert.Equal(original,MessageOrigins.Get(value));Assert.Equal(source.ReceivedOn,value.ReceivedOn);});
    }
    static IFuturesTradeSessionBarSignalEventContext Context(TimeProvider clock)
    {
        var context=Substitute.For<IFuturesTradeSessionBarSignalEventContext>();context.TimeProvider.Returns(clock);
        context.ActorId.Returns(new ActorMailboxId(ActorType.Event,FuturesTradeSessionBarSignalEventActor.ActorName));
        context.Logger.Returns(NullLogger<FuturesTradeSessionBarSignalEventActor>.Instance);return context;
    }
    static FuturesTradeSessionBarPublishedCompleteEvent Source()
    {
        var series=MarketSeriesIdentity.ForFuturesSeries(new FuturesSeriesId("ES","calendar-front","unadjusted",1));
        var entity=new FuturesTradeSessionBarEntityId(series,TimeFrameType.FifteenSeconds);
        return new(){Subject=new(ActorType.Event,FuturesTradeSessionBarSignalEventActor.ActorName,FuturesTradeSessionBarPublishedCompleteEvent.Verb,entity.Format()),
            Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EntityId=entity,AggregateId=entity.Format(),EventSource="Controlled actual terminal bar",ReceivedOn=At.UtcDateTime,
            Bar=new(){MarketSeriesIdentity=series,ObservationId=FuturesTradeSessionBarId.Create(series,TimeFrameType.FifteenSeconds,At,42),ContractId="ES20261218",
                ValueDate=new(2026,11,4),TimeFrame=TimeFrameType.FifteenSeconds,IntervalStartUtc=At.AddSeconds(-15),IntervalEndUtc=At,
                Open=6000,High=6001,Low=5999,Close=6000.25m,Volume=10,TradeCount=4,PriceVolumeSum=60000,
                FirstSourceSequence=39,LastSourceSequence=42,FirstMarketEventUtc=At.AddSeconds(-14),LastMarketEventUtc=At.AddSeconds(-1),
                CalculatedAtUtc=At,CalculationVersion="trade-session-bar-v1",IsComplete=true,IsValid=true,
                CalculationMethod=MarketSignalCalculationMethod.ClosedObservation,StreamEpochId=Guid.NewGuid()}};
    }
    static byte[] Wire<T>(T value){var buffer=new ArrayBufferWriter<byte>();NatsMessagePackSerializer<T>.Default.Serialize(buffer,value);return buffer.WrittenSpan.ToArray();}
    static string Sha(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    sealed class Message(byte[] bytes,MessageOrigin? origin,ActorSubject subject,ActorSubject? sourceSubject=null):IActorMessage,IActorDeliveryCompletion
    {
        public readonly TaskCompletionSource<bool> Settled=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Disposed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Decodes,Disposals;
        public MessageOrigin? Origin=>origin;public ActorSubject Subject=>subject;public ActorSubject ReplySubject{get;set;}=default!;
        public ActorSubject SourceSubject=>sourceSubject??subject;
        public TEvent? AsEvent<TEvent>()where TEvent:class,IEvent
        {Decodes++;return MessageOrigins.Restore(NatsMessagePackSerializer<TEvent>.Default.Deserialize(new ReadOnlySequence<byte>(bytes))!,origin);}
        public TCommand? AsCommand<TCommand>()where TCommand:class,ICommand=>null;
        public TQuery? AsQuery<TQuery,TResult>()where TQuery:class,IQuery<TResult>where TResult:class=>null;
        public ValueTask ReplyAsync<TResult>(TResult result)where TResult:class=>ValueTask.CompletedTask;
        public ValueTask CompleteDeliveryAsync(bool succeeded){Settled.TrySetResult(succeeded);return ValueTask.CompletedTask;}
        public void ReleasePayload(){}public void Dispose(){Disposals++;Disposed.TrySetResult();}
    }
    sealed class BrokerBatch(IReadOnlyList<IActorMessage> children):IRealtimeBrokerBatch
    {
        public readonly TaskCompletionSource Disposed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<IActorMessage> Messages=>children;public ActorSubject Subject=>children[0].Subject;
        public ActorSubject ReplySubject{get;set;}=default!;
        public TEvent? AsEvent<TEvent>()where TEvent:class,IEvent=>null;
        public TCommand? AsCommand<TCommand>()where TCommand:class,ICommand=>null;
        public TQuery? AsQuery<TQuery,TResult>()where TQuery:class,IQuery<TResult>where TResult:class=>null;
        public ValueTask ReplyAsync<TResult>(TResult result)where TResult:class=>ValueTask.CompletedTask;
        public ValueTask CompleteDeliveryAsync(bool succeeded)=>ValueTask.CompletedTask;
        public ValueTask CompleteFencedAsync()=>ValueTask.CompletedTask;
        public void ReleasePayload(){}public void Dispose()=>Disposed.TrySetResult();
    }
}
