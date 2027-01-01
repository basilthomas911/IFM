using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class DailyFuturesReceiverTransportTests
{
    sealed class NativeFuturesTheoryAttribute:TheoryAttribute
    {public NativeFuturesTheoryAttribute(){if(new[]{"IFM_TEST_NATS_SERVER","IFM_TEST_NATIVE_REPLAY_LIBRARY","IFM_TEST_REPLAY_SESSION_PROCESS"}.Any(name=>string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))))Skip="Requires separately owned native futures replay artifacts and ephemeral broker.";}}
    sealed class Recorder:IMarketDataOperationsRecorder
    {
        public int Published,Failed;
        public void Record(in MarketDataOperationMeasurement value)
        {if(value.Stage==MarketDataOperationStage.DatabentoGenerationIngress){if(value.Outcome==MarketDataOperationOutcome.Published)Interlocked.Increment(ref Published);if(value.Outcome==MarketDataOperationOutcome.Failed)Interlocked.Increment(ref Failed);}}
    }
    [NativeFuturesTheory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(true,true)]
    public async Task Ordinary_futures_receiver_catches_up_native_ES_twoVX_and_deduplicates_without_material_redispatch(bool authenticated,bool remoteRpc)
    {
        await using var fixture=new ReplayUniverseOwnerTests.Fixture();var clock=fixture.Clock;
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        var brokerClock=new BacktestingEmulatorClock(clock);var ledger=new EmulatorLedger(brokerClock.CreateScenario("CONTROLLED-DAILY-TRANSPORT",50000,1,TimeSpan.FromSeconds(2)),brokerClock);
        var direct=Substitute.For<IReplayTickAggregationEventPublisher>();direct.BusinessClock.Returns(clock);direct.JoinsSourceFrame.Returns(true);direct.IsRunning.Returns(true);
        direct.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>()).Returns(call=>{call.Arg<ITickQuoteBufferLease>().Dispose();return ValueTask.CompletedTask;});
        using var pool=new TickQuoteBufferPool([(1,16)]);var ready=false;
        var states=new InMemoryMarketDataServiceStore();var registrations=new DatabentoContractRegistrationRegistry([],new(){FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),Contracts=[]});
        await using var owner=await ReplayEsMarketDataOwner.PrepareAsync(fixture.Dataset,clock,barrier,registry,direct,pool,Substitute.For<ITickLiveEventSink>(),ledger,brokerClock,
            ()=>ready,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(20),default,new(states,registrations),initializationReady:()=>true,
            replayNativeServices:fixture.Child(MarketDataLane.FuturesGlbx),nativeLaneFactory:lane=>fixture.Child(lane));
        await owner.Api.PrepareSessionAsync(fixture.Dataset.ValueDate);
        var admissions=new DatasetWorkerAdmissionRegistry();foreach(var dataset in new[]{"GLBX.MDP3","XCBF.PITCH"})
        {var identity=new DatasetWorkerAdmission(dataset,fixture.Dataset.ValueDate,clock.Identity.RunId,clock.WorkerGenerationId,7);admissions.Admit(identity);owner.BindDatasetAdmission(admissions,identity);}
        await owner.Api.StartAsync(fixture.Dataset.ValueDate);
        var initial=barrier.BeginFrame(clock.Identity,1);using(registry.EnterRoot(initial))await owner.PublishInitializationAsync(initial,default);
        initial.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        var directCount=direct.ReceivedCalls().Count(call=>call.GetMethodInfo().Name=="PublishAsync");
        await using var broker=await OwnedComponentNatsServer.StartAsync(fixture.Root,authenticated);
        await using var connections=broker.Authentication is {} auth?new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,auth):new NatsConnectionManager();
        await using var connection=new MarketDataHostConnection(connections,broker.Endpoint,"daily-futures-"+Guid.NewGuid().ToString("N"),clock);
        var unusedOptions=Substitute.For<IOptionChainCache>();var mirror=new MarketDataReadMirror(unusedOptions,clock);
        var remoteAdmissions=new MarketDataRemoteAdmission();var api=new MarketDataApiClient(connection,mirror,remoteAdmissions);
        var dispatcher=new MarketDataApiDispatcher(owner.Api);using var stopping=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var client=await connection.GetClientAsync(stopping.Token);
        await using var subscription=await client.Connection.SubscribeCoreAsync<MarketDataHostRequest>(connection.ControlSubject("api/GetBackendReadSnapshotAsync"),serializer:NatsMessagePackSerializer<MarketDataHostRequest>.Default,cancellationToken:stopping.Token);
        await client.PingAsync(stopping.Token);
        async Task Serve()
        {
            try{await foreach(var message in subscription.Msgs.ReadAllAsync(stopping.Token))
            {Assert.Equal("api/GetBackendReadSnapshotAsync",message.Data!.Path);var payload=await dispatcher.InvokeAsync(MarketDataHostConnection.Decode<MarketDataApiCall>(message.Data.Payload),stopping.Token);
                await message.ReplyAsync(new MarketDataHostReply(payload,null),serializer:NatsMessagePackSerializer<MarketDataHostReply>.Default,cancellationToken:stopping.Token);}}
            catch(OperationCanceledException)when(stopping.IsCancellationRequested){}
        }
        var serving=Serve();var publisher=Substitute.For<ITickAggregationEventPublisher>();var prices=new ConcurrentQueue<FuturesMarketPriceUpdatedRealtimeEvent>();
        publisher.PublishAsync(Arg.Any<FuturesMarketPriceUpdatedRealtimeEvent>(),Arg.Any<CancellationToken>()).Returns(call=>{prices.Enqueue(call.Arg<FuturesMarketPriceUpdatedRealtimeEvent>());return ValueTask.CompletedTask;});
        var supervisor=Substitute.For<IActorSupervisor>();supervisor.IsReady.Returns(true);var recorder=new Recorder();
        using var receiver=new MarketDataClientReceiver(connection,remoteRpc?api:owner.Api,mirror,remoteAdmissions,publisher,recorder,supervisor,NullLogger<MarketDataClientReceiver>.Instance,businessClock:clock,replayScheduler:owner.BusinessSchedule);
        try
        {
            await receiver.StartAsync(stopping.Token);await remoteAdmissions.WaitForPublicationsAsync(stopping.Token);
            await owner.BusinessSchedule.WaitForOwnersAsync(["MarketDataClientReceiver/Reconcile"],TimeSpan.FromSeconds(3),stopping.Token);
            var frame=barrier.BeginFrame(clock.Identity,barrier.QuiescentFrameSequence(clock.Identity)+1);using(registry.EnterRoot(frame))await owner.BusinessSchedule.DispatchDueAsync(frame,stopping.Token);
            frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(stopping.Token);
            foreach(var contract in new[]{"ES20261218","VX20261118","VX20261216"}){Assert.True(mirror.TryGetLastTickPrice(contract,out var actual));Assert.True(owner.Api.TryGetLastTickPrice(contract,out var original));Assert.Equal(MessagePack.MessagePackSerializer.Serialize(original),MessagePack.MessagePackSerializer.Serialize(actual));}
            Assert.Empty(prices);var snapshot=await api.GetBackendReadSnapshotAsync(stopping.Token);Assert.Equal(2,snapshot.Status.Datasets.Count);Assert.All(snapshot.Status.Datasets,item=>Assert.Equal("Futures",item.Role));
            Assert.Empty(snapshot.OptionObservations??[]);
            foreach(var envelope in snapshot.CurrentValues.Concat(snapshot.CurrentValues))
                await client.Connection.PublishAsync(connection.Publications("Futures",envelope.WorkerInstanceId),envelope,serializer:NatsMessagePackSerializer<DatasetPublicationEnvelope>.Default,cancellationToken:stopping.Token);
            while(Volatile.Read(ref recorder.Published)+Volatile.Read(ref recorder.Failed)<snapshot.CurrentValues.Length*2)await Task.Delay(5,stopping.Token);
            Assert.Equal(snapshot.CurrentValues.Length,recorder.Published);Assert.Equal(snapshot.CurrentValues.Length,recorder.Failed);
            Assert.Equal(3,prices.Count);Assert.All(prices,item=>{Assert.Equal(Guid.Empty,item.Id);Assert.Equal(FuturesMarketPriceUpdateSource.Unknown,item.UpdateSource);});
            Assert.DoesNotContain(publisher.ReceivedCalls(),call=>call.GetArguments().Any(arg=>arg is FuturesTickTradeDataChangedEvent or FuturesTickQuoteDataChangedEvent));
            Assert.Equal(directCount,direct.ReceivedCalls().Count(call=>call.GetMethodInfo().Name=="PublishAsync"));Assert.Empty(unusedOptions.ReceivedCalls());Assert.Equal(0,barrier.OutstandingCount);
            ready=true;await owner.RunAsync(TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(20),stopping.Token,default);
            Assert.True(direct.ReceivedCalls().Count(call=>call.GetMethodInfo().Name=="PublishAsync")>directCount);
            Assert.DoesNotContain(publisher.ReceivedCalls(),call=>call.GetArguments().Any(arg=>arg is FuturesTickTradeDataChangedEvent or FuturesTickQuoteDataChangedEvent));
        }
        finally{await receiver.StopAsync(default);stopping.Cancel();await serving;}
    }
}
