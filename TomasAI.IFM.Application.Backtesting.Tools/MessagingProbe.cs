using System.Text.Json;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;

/// <summary>Authenticates the real managed transport against separate Backtesting NATS accounts.</summary>
internal static class MessagingProbe
{
    public static async Task<int> RunAsync(string credentialPath, string outputPath)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(credentialPath))!;
        const string url = "nats://127.0.0.1:14222";
        var checks = new List<string>();
        var status = "Failed";
        string? errorType = null;
        string stage = "Authenticate";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        await using var control = new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,
            new NatsAuthOpts { Username = "ifm_backtest_control", Password = credentials["nats-control"] });
        await using var runtime = new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,
            new NatsAuthOpts { Username = "ifm_backtest_runtime", Password = credentials["nats-runtime"] });
        await using var reset = new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,
            new NatsAuthOpts { Username = "ifm_backtest_reset", Password = credentials["nats-reset"] });
        try
        {
            var controlClient = await control.GetClientAsync(url, token);
            _ = await controlClient.PingAsync(token);
            checks.Add("ControlTransportAuthenticatesWithoutCredentialsInUrl");
            var runtimeClient = await runtime.GetClientAsync(url, token);
            _ = await runtimeClient.PingAsync(token);
            checks.Add("RuntimeTransportAuthenticatesWithoutCredentialsInUrl");
            await VerifyActorCausalityAsync(control, token, value => stage = value);
            checks.Add("ActualCoreConsumerAndActorHoldFrameUntilHandlerSettlementAndCleanup");
            await VerifyActorCausalityAsync(control, token, value => stage = value, joinedTickPublisher: true);
            checks.Add("NormalJoinedTickPublisherPreservesActualNatsActorFrameThroughHandlerSettlement");
            await VerifyDurableQueueCausalityAsync(control, token, value => stage = value);
            checks.Add("ActualProjectorQueueRestoresCausalClockAndHoldsFrameThroughDurableACK");
            await VerifyJetStreamActorCausalityAsync(runtime, reset, token, value => stage = value);
            checks.Add("ActualJetStreamConsumerAndActorHoldFrameThroughAdmissionAndHandlerCompletion");
            var generation = new ReplayGeneration(Guid.NewGuid(), 1);
            var logicalAt = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
            var clock = new ReplayTimeProvider(logicalAt, generation);
            var scoped = new BacktestingNatsOptions(generation, clock, control);
            var entity = Guid.NewGuid().ToString("N");
            var subject = new ActorSubject(ActorType.Notify, "BacktestingQualification", "Observe", entity);
            await using (var subscription = await controlClient.Connection.SubscribeCoreAsync<byte[]>(subject.ToString(),
                serializer: NatsDefaultSerializer<byte[]>.Default, cancellationToken: token))
            {
                _ = await controlClient.Connection.PingAsync(token); // Confirm SUB before publication.
                var incoming = subscription.Msgs.ReadAsync(token).AsTask();
                var frame = Guid.NewGuid();
                await using (var compatibility = new CompatibilityProducer(scoped))
                {
                    using (clock.EnterReplayFrame(generation.RunId, clock.WorkerGenerationId, frame))
                        await compatibility.PostEventAsync(new DomainEvent { Subject = subject, EntityId = entity,
                            AggregateId = entity, Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EventSource = "ReadOnlyTransportQualification" }).WaitAsync(token);
                    var message = await incoming.WaitAsync(token);
                    message.EnsureSuccess();
                    var origin = MessageOriginHeaders.Read(message.Headers) ?? throw new InvalidDataException("Scoped transport lost origin metadata.");
                    var decoded = new NatsMessagePackDataSerializer().Deserialize<DomainEvent>(message.Data!);
                    if (origin.RunId != generation.RunId || origin.Generation != clock.WorkerGenerationId || origin.ReplayFrameId != frame ||
                        origin.ReplayMessageId is null || origin.OriginatedAtUtc != logicalAt || decoded?.ReceivedOn != logicalAt.UtcDateTime)
                        throw new InvalidDataException("Scoped compatibility transport changed its logical origin or event receipt.");
                }
                if (await control.ProbeAsync(token) is null) throw new InvalidDataException("Compatibility producer disposed its borrowed connection.");
                checks.Add("CompatibilityProducerUsesBorrowedAuthenticatedConnectionAndLogicalOrigin");
            }
            var controlJs = await control.GetJetStreamContextAsync(url, token);
            var runtimeJs = await runtime.GetJetStreamContextAsync(url, token);
            var streamName = "BACKTEST_QUAL_" + Guid.NewGuid().ToString("N");
            var created = false;
            try
            {
                await controlJs.CreateStreamAsync(new StreamConfig(streamName, ["backtest.qualification." + streamName])
                    { Storage = StreamConfigStorage.Memory }, token);
                created = true;
                try
                {
                    await runtimeJs.GetStreamAsync(streamName, cancellationToken: token);
                    throw new InvalidDataException("Runtime unexpectedly accessed the control account stream.");
                }
                catch (NatsJSApiException error) when (error.Error.Code == 404) { }
                checks.Add("RuntimeCannotReadControlAccountStream");
            }
            finally
            {
                if (created)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await controlJs.DeleteStreamAsync(streamName, cleanup.Token);
                    checks.Add("OwnedQualificationStreamReleased");
                }
            }
            status = "Passed";
        }
        catch (Exception error) { errorType = error.GetType().FullName; }
        var report = new { Status = status, InstanceId = credentials["instance"], Checks = checks, ErrorType = errorType,
            FailureStage = status == "Failed" ? stage : null, CredentialsInUrl = false, TradingWorkersStarted = false };
        var output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report));
        return status == "Passed" ? 0 : 1;
    }

    sealed class CompatibilityProducer(INatsProducerOptions options) : NatsEventProducer(options, NullLogger.Instance)
    {
        public override Task PostEventAsync(IEvent value) => SendEventAsync(((DomainEvent)value).EntityId, (DomainEvent)value);
    }

    static async Task VerifyActorCausalityAsync(NatsConnectionManager connection, CancellationToken token, Action<string> stage,
        bool joinedTickPublisher = false)
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(at, generation);
        var barrier = new ReplayCausalBarrier(generation);
        var work = new ReplayCausalWorkRegistry(clock, barrier); work.RequireFrames();
        var options = new BacktestingNatsOptions(generation, clock, connection, work);
        var failure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var container = new ContainerInstance(type => type == typeof(IActorThreadQueue)
            ? new ActorThreadQueueV2() : type == typeof(IRealtimePublicationCapture) ? null!
            : throw new InvalidOperationException("Unexpected qualification dependency: " + type.Name));
        var supervisor = new ActorSupervisor(container, new QualificationLogger<ActorSupervisor>(failure),
            new ActorAdmissionOptions(), new ActorAdmissionController(new ActorAdmissionOptions()), messageOriginScope: work);
        var subject = new ActorSubject(ActorType.Realtime,
            joinedTickPublisher ? FuturesTickTradeDataChangedEvent.Actor : "BacktestingCausalQualification" + Guid.NewGuid().ToString("N"),
            joinedTickPublisher ? FuturesTickTradeDataChangedEvent.Verb : "Observe", "ES");
        var actor = new QualificationActor(subject.ActorId, new ActorMailbox(supervisor, subject.ActorId), clock, joinedTickPublisher);
        supervisor.AddActor(actor);
        await using var consumer = new NatsActorConsumer(options, new QualificationLogger<NatsActorConsumer>(failure));
        await using var producer = new NatsActorProducer(options, NullLogger.Instance);
        await using var joined = joinedTickPublisher ? new TickAggregationEventPublisher(supervisor, timeProvider: clock, replayBinding: work) : null;
        try
        {
            stage("StartCoreConsumer");
            await consumer.StartAsync(supervisor, ActorType.Realtime, "", token);
            stage("StartCoreProducer");
            await producer.StartAsync(subject.ActorId, token);
            if (joined is not null)
            {
                supervisor.AddProducer(subject.ActorId, producer);
                await joined.StartAsync(token);
            }
            var root = barrier.BeginFrame(generation, 1);
            using (work.EnterRoot(root))
            {
                if (joined is not null)
                {
                    var date = DateOnly.FromDateTime(at.UtcDateTime); var ns = (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
                    await joined.PublishAsync(new FuturesTickTradeDataChangedEvent
                    {
                        Subject = subject, EntityId = new("ES20261218", date, AssetTypeId.Futures), AggregateId = "ES",
                        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EventSource = "ControlledJoinedActorQualification",
                        TickDataId = new("ES20261218", date, 1, at.UtcDateTime), Dataset = "GLBX.MDP3", DefinitionDate = date,
                        PublisherId = 1, InstrumentId = 10252, AssetTypeId = AssetTypeId.Futures,
                        TradeData = new(123, ns, ns, 0, 7_400_000_000_000, 7400, 1, (byte)'T', (byte)'B', 0)
                    }, token);
                }
                else await producer.SendAsync(subject, new DomainEvent { Subject = subject, EntityId = "ES", AggregateId = "ES",
                    Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EventSource = "TechnicalActorQualification" }).AsTask().WaitAsync(token);
            }
            stage("WaitForActualActorHandler");
            root.CompleteAfterDurableEffectsRegistered();
            await Task.WhenAny(actor.Entered.Task, failure.Task).WaitAsync(token);
            if (failure.Task.IsCompletedSuccessfully)
            {
                var error = failure.Task.Result;
                stage("ActualTransportFault:" + error.GetType().Name + (error.Message.StartsWith("REPLAY.", StringComparison.Ordinal) ? ":" + error.Message : ""));
                throw new InvalidOperationException("Technical actor delivery failed.", error);
            }
            if (barrier.OutstandingCount < 1 || clock.GetUtcNow() != at)
                throw new InvalidDataException("Replay frame escaped while its actual actor handler was pending.");
            actor.Release.TrySetResult();
            stage("WaitForActualCausalDrain");
            await barrier.WaitForQuiescenceAsync(token);
            if (actor.Processed != 1 || actor.ObservedFrame != root.FrameId || actor.ObservedAt != at || clock.ReplayFrameId is not null)
                throw new InvalidDataException("Actual consumer/actor changed causal origin or released processing early.");
            stage("StopTechnicalActorRuntime");
        }
        finally
        {
            actor.Release.TrySetResult();
            await consumer.StopAsync();
            await supervisor.ShutdownAsync(token);
        }
    }

    sealed class QualificationActor(ActorMailboxId id, IActorMailbox mailbox, ReplayTimeProvider clock, bool joinedTick = false) : IActor
    {
        public ActorMailboxId Id => id;
        public IActorMailbox Mailbox => mailbox;
        public bool IsRunning => true;
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Guid? ObservedFrame;
        internal DateTimeOffset ObservedAt;
        internal int Processed;
        public ValueTask StartAsync(IActorSupervisor supervisor) => ValueTask.CompletedTask;
        public ValueTask StopAsync() { Release.TrySetResult(); return ValueTask.CompletedTask; }
        public async ValueTask HandleMessageAsync(IActorMessage message)
        {
            if (joinedTick)
            {
                var tick = message.AsEvent<FuturesTickTradeDataChangedEvent>();
                if (tick is null || tick.TradeData.SourceSequence != 123 || tick.TradeData.Price != 7400)
                    throw new InvalidDataException("Joined native tick payload changed during actual actor delivery.");
            }
            else if (message.AsEvent<DomainEvent>() is null) throw new InvalidDataException("Qualification event could not be decoded.");
            ObservedFrame = clock.ReplayFrameId; ObservedAt = clock.GetUtcNow(); Entered.TrySetResult();
            await Release.Task.ConfigureAwait(false);
            if (ObservedFrame != clock.ReplayFrameId) throw new InvalidDataException("Actor lost its replay frame across await.");
            Interlocked.Increment(ref Processed);
        }
    }

    [MessagePack.MessagePackObject(AllowPrivate = true)]
    internal sealed class QualificationEvent : IEvent<ActorEntityId>
    {
        [MessagePack.Key(0)] public ActorSubject Subject { get; init; }
        [MessagePack.Key(1)] public string EntityId { get; init; } = "";
        [MessagePack.Key(2)] public Guid Id { get; init; }
        [MessagePack.Key(3)] public long EventId { get; init; }
        [MessagePack.Key(4)] public Guid CommandId { get; init; }
        [MessagePack.Key(5)] public string AggregateId { get; init; } = "";
        [MessagePack.Key(6)] public string EventSource { get; init; } = "";
        [MessagePack.Key(7)] public DateTime ReceivedOn { get; init; }
        [MessagePack.IgnoreMember] public string UserName => "technical-qualification";
        [MessagePack.IgnoreMember] public string EventName => nameof(QualificationEvent);
        [MessagePack.IgnoreMember] public EventType EventType => EventType.DomainEvent;
        [MessagePack.IgnoreMember]
        ActorEntityId IEvent<ActorEntityId>.EntityId { get => new(EntityId); init => EntityId = value.Format(); }
    }

    static async Task VerifyJetStreamActorCausalityAsync(NatsConnectionManager connection, NatsConnectionManager reset,
        CancellationToken token, Action<string> stage)
    {
        stage("VerifyPrivateRuntimeEventNamespace");
        var js = await connection.GetJetStreamContextAsync(BacktestingNatsOptions.DedicatedUrl, token);
        await foreach (var existing in js.ListStreamsAsync("Event.>", token))
            throw new InvalidOperationException("Technical qualification refuses an existing runtime Event namespace.");
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), generation);
        var barrier = new ReplayCausalBarrier(generation); var work = new ReplayCausalWorkRegistry(clock, barrier); work.RequireFrames();
        var stream = "BACKTEST_EVENT_QUAL_" + Guid.NewGuid().ToString("N");
        var subject = new ActorSubject(ActorType.Event, "BacktestingEventQualification" + Guid.NewGuid().ToString("N"), "Observe", "ES");
        var options = new BacktestingNatsOptions(generation, clock, connection, work)
            { StreamName = stream, DurableConsumerName = stream + "_CONSUMER", FilterSubject = subject.ToString() };
        var failure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = new ActorSupervisor(new ContainerInstance(type => type == typeof(IActorThreadQueue)
            ? new ActorThreadQueueV2() : throw new InvalidOperationException("Unexpected Event qualification dependency: " + type.Name)),
            new QualificationLogger<ActorSupervisor>(failure), new ActorAdmissionOptions(), new ActorAdmissionController(new ActorAdmissionOptions()), messageOriginScope: work);
        var actor = new QualificationActor(subject.ActorId, new ActorMailbox(supervisor, subject.ActorId), clock); supervisor.AddActor(actor);
        await using var consumer = new NatsJetStreamActorConsumer(options, new QualificationLogger<NatsJetStreamActorConsumer>(failure));
        await using var producer = new NatsJetStreamActorProducer(options, new QualificationLogger<NatsJetStreamActorProducer>(failure));
        try
        {
            stage("StartActualJetStreamConsumer"); await consumer.StartAsync(supervisor, ActorType.Event, "", token);
            _ = await js.GetStreamAsync(stream, cancellationToken: token); // Refuse namespace reuse/races before publishing.
            await producer.StartAsync(subject.ActorId, token);
            var root = barrier.BeginFrame(generation, 1);
            using (work.EnterRoot(root))
                await producer.SendAsync<QualificationEvent, ActorEntityId>(subject,
                    new QualificationEvent { Subject = subject, EntityId = "ES", AggregateId = "ES", Id = Guid.NewGuid(), CommandId = Guid.NewGuid(),
                        EventSource = "TechnicalJetStreamQualification" }, token);
            root.CompleteAfterDurableEffectsRegistered(); stage("WaitForActualJetStreamActorHandler");
            await Task.WhenAny(actor.Entered.Task, failure.Task).WaitAsync(token);
            if (failure.Task.IsCompletedSuccessfully) throw new InvalidOperationException("Technical JetStream actor failed.", failure.Task.Result);
            if (barrier.OutstandingCount < 1 || actor.ObservedFrame != root.FrameId)
                throw new InvalidDataException("JetStream released the replay frame before its actual handler completed.");
            actor.Release.TrySetResult(); stage("WaitForActualJetStreamCausalDrain");
            var draining = barrier.WaitForQuiescenceAsync(token);
            await Task.WhenAny(draining, failure.Task).WaitAsync(token);
            if (failure.Task.IsCompletedSuccessfully)
            {
                var error = failure.Task.Result;
                stage("JetStreamCompletionFault:" + error.GetType().Name + ":" + error.TargetSite?.Name +
                    (error.Message.StartsWith("REPLAY.", StringComparison.Ordinal) ? ":" + error.Message : ""));
                throw new InvalidOperationException("Technical JetStream completion failed.", error);
            }
            await draining;
            if (actor.Processed != 1) throw new InvalidDataException("Technical Event handler did not finish exactly once.");
            stage("StopActualJetStreamRuntime");
        }
        finally
        {
            actor.Release.TrySetResult();
            try
            {
                using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await consumer.StopAsync(shutdown.Token); }
                finally { await supervisor.ShutdownAsync(shutdown.Token); }
            }
            finally
            {
                // Runtime identities intentionally cannot delete streams. Use
                // the reset identity in the same isolated bootstrap account,
                // and release this exact unique technical stream even on failure.
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var cleanupJs = await reset.GetJetStreamContextAsync(BacktestingNatsOptions.DedicatedUrl, cleanup.Token);
                try { await cleanupJs.DeleteStreamAsync(stream, cleanup.Token); }
                catch (NatsJSApiException error) when (error.Error.Code == 404) { }
            }
        }
    }

    sealed class QualificationLogger<T>(TaskCompletionSource<Exception> failure) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error && exception is not null) failure.TrySetResult(exception);
        }
    }

    static async Task VerifyDurableQueueCausalityAsync(NatsConnectionManager connection, CancellationToken token, Action<string> stage)
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(at, generation); var barrier = new ReplayCausalBarrier(generation);
        var work = new ReplayCausalWorkRegistry(clock, barrier); work.RequireFrames();
        var options = new BacktestingNatsOptions(generation, clock, connection, work);
        var name = "BacktestQualification_" + Guid.NewGuid().ToString("N");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventTypeRegistry.Default.Register<DomainEvent>("backtesting.queue-qualification/v1", typeof(DomainEvent).AssemblyQualifiedName!);
        var queue = new NatsJSDurableReplayQueue(options);
        try
        {
            await queue.DequeueAsync(name, async value =>
            {
                if (clock.ReplayFrameId != MessageOrigins.Get(value)?.ReplayFrameId || clock.GetUtcNow() != at)
                    throw new InvalidDataException("Actual projector queue lost its replay context.");
                entered.TrySetResult(); await release.Task.ConfigureAwait(false);
                if (clock.ReplayFrameId is null) throw new InvalidDataException("Projector queue lost context across await.");
                return TomasAI.IFM.Shared.EventProjector.EventProjectorDeliveryResult.Completed;
            }, token);
            stage("PrepareActualProjectorQueue");
            await queue.StartAsync(name, TimeSpan.FromSeconds(10), token);
            var root = barrier.BeginFrame(generation, 1);
            using (work.EnterRoot(root))
                await queue.EnqueueAsync(name, new DomainEvent { Id = Guid.NewGuid(), EventId = 1,
                    EntityId = "ES", AggregateId = "ES", EventSource = "TechnicalQueueQualification" }, token);
            root.CompleteAfterDurableEffectsRegistered();
            stage("WaitForActualProjectorQueueHandler");
            await entered.Task.WaitAsync(token);
            if (barrier.OutstandingCount != 1) throw new InvalidDataException("Durable projection released before handler completion.");
            release.TrySetResult(); stage("WaitForActualProjectorQueueACK");
            await barrier.WaitForQuiescenceAsync(token);
            if (clock.ReplayFrameId is not null) throw new InvalidDataException("Projector scope leaked to the controller.");
        }
        finally
        {
            release.TrySetResult(); await queue.DisposeAsync();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var js = await connection.GetJetStreamContextAsync(BacktestingNatsOptions.DedicatedUrl, cleanup.Token);
            foreach (var stream in new[] { "IFM_" + name + "_PROCESS", "IFM_" + name + "_REPLAY" })
                try { await js.DeleteStreamAsync(stream, cleanup.Token); }
                catch (NatsJSApiException error) when (error.Error.Code == 404) { }
        }
    }
}
