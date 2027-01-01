using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

internal static class OptionsSnapshotTransportQualification
{
    sealed class ReceiverLog:ILogger<MarketDataClientReceiver>
    {
        public readonly TaskCompletionSource Duplicate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state)where TState:notnull=>null;
        public bool IsEnabled(LogLevel level)=>true;
        public void Log<TState>(LogLevel level,EventId eventId,TState state,Exception? exception,Func<TState,Exception?,string> formatter)
        {if(formatter(state,exception).StartsWith("Option observation not admitted",StringComparison.Ordinal))Duplicate.TrySetResult();}
    }
    sealed class Application(ReplayTimeProvider clock):ReplayApplicationServicesBase,IReplayClockBinding
    {public TimeProvider BusinessClock=>clock;}
    sealed class Host(ReplayOptionsStartupOwner owner):ReplayHostServicesBase,IReplayClockBinding
    {
        public TimeProvider BusinessClock=>owner.BusinessClock;
        public override Task<MarketDataReadSnapshot> GetBackendReadSnapshotAsync(CancellationToken token=default)
        {token.ThrowIfCancellationRequested();return Task.FromResult(owner.ReadSnapshot());}
    }

    public static async Task VerifyAsync(ReplayOptionsStartupOwner owner,ReplayTimeProvider clock,OwnedComponentNatsServer broker,string scope)
    {
        await using var connections=broker.Authentication is {} auth?new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,auth):new NatsConnectionManager();
        await using var connection=new MarketDataHostConnection(connections,broker.Endpoint,scope,clock);
        var cache=Substitute.For<IOptionChainCache>();var mirror=new MarketDataReadMirror(cache,clock);
        var admission=new MarketDataRemoteAdmission();var remote=new MarketDataApiClient(connection,mirror,admission);
        await using var backend=new RustMarketDataApi(new Application(clock),new Host(owner),MarketDataRecoveryOwnership.FileReplay);
        var dispatcher=new MarketDataApiDispatcher(backend);
        using var stopping=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var client=await connection.GetClientAsync(stopping.Token);
        await using var subscription=await client.Connection.SubscribeCoreAsync<MarketDataHostRequest>(connection.ControlSubject("api/GetBackendReadSnapshotAsync"),
            serializer:NatsMessagePackSerializer<MarketDataHostRequest>.Default,cancellationToken:stopping.Token);
        await client.PingAsync(stopping.Token);
        async Task ServeAsync()
        {
            try
            {
                await foreach(var message in subscription.Msgs.ReadAllAsync(stopping.Token))
                {
                    Assert.Equal("api/GetBackendReadSnapshotAsync",message.Data!.Path);
                    var call=MarketDataHostConnection.Decode<MarketDataApiCall>(message.Data.Payload);
                    var payload=await dispatcher.InvokeAsync(call,stopping.Token);
                    await message.ReplyAsync(new MarketDataHostReply(payload,null),serializer:NatsMessagePackSerializer<MarketDataHostReply>.Default,cancellationToken:stopping.Token);
                }
            }
            catch(OperationCanceledException)when(stopping.IsCancellationRequested){}
        }
        var serving=ServeAsync();var publisher=Substitute.For<ITickAggregationEventPublisher>();
        var received=new List<FuturesTickTradeDataChangedEvent>();
        publisher.PublishAsync(Arg.Any<FuturesTickTradeDataChangedEvent>(),Arg.Any<CancellationToken>()).Returns(call=>{received.Add(call.Arg<FuturesTickTradeDataChangedEvent>());return ValueTask.CompletedTask;});
        var supervisor=Substitute.For<IActorSupervisor>();supervisor.IsReady.Returns(true);
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry);
        var log=new ReceiverLog();
        using var receiver=new MarketDataClientReceiver(connection,remote,mirror,admission,publisher,Substitute.For<TomasAI.IFM.Application.MarketData.MarketOutlook.IMarketDataOperationsRecorder>(),supervisor,
            log,businessClock:clock,replayScheduler:scheduler);
        try
        {
            var snapshot=await remote.GetBackendReadSnapshotAsync(stopping.Token);
            Assert.Equal(owner.Identity!.Generation,Assert.Single(snapshot.Status.Datasets,row=>row.Role=="Options").GenerationId);
            Assert.NotEmpty(snapshot.OptionObservations??[]);
            await receiver.StartAsync(stopping.Token);
            // This signal requires the real separate publication connection to authenticate, subscribe and receive PONG.
            await admission.WaitForPublicationsAsync(stopping.Token);
            await scheduler.WaitForOwnersAsync(["MarketDataClientReceiver/Reconcile"],TimeSpan.FromSeconds(3),stopping.Token);
            var frame=barrier.BeginFrame(clock.Identity,1);
            using(registry.EnterRoot(frame))await scheduler.DispatchDueAsync(frame,stopping.Token);
            frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(stopping.Token);
            Assert.NotEmpty(received);Assert.All(received,row=>Assert.NotNull(row.OptionMarketPriceObservation));
            Assert.True(admission.Options.TryGet("GLBX.MDP3",out var actual));Assert.Equal(owner.Identity.Generation,actual.GenerationId);
            Assert.All(received,row=>Assert.Equal(clock.GetUtcNow().AddTicks(-1000),row.OptionMarketPriceObservation!.OptionTickData.ObservedAtUtc));
            var count=received.Count;
            // Real redelivery of an already caught-up native envelope must not reach the actor publisher twice.
            await client.Connection.PublishAsync(connection.Publications("Options",owner.Identity.Worker),snapshot.OptionObservations![0],
                serializer:NatsMessagePackSerializer<DatasetPublicationEnvelope>.Default,cancellationToken:stopping.Token);
            await log.Duplicate.Task.WaitAsync(stopping.Token);Assert.Equal(count,received.Count);
        }
        finally
        {
            await receiver.StopAsync(CancellationToken.None);stopping.Cancel();await serving;
        }
    }
}
