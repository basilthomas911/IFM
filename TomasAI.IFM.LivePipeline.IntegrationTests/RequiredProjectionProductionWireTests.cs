using System.Reflection;
using NATS.Net;
using MessagePack;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.IntegrationTesting;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class RequiredProjectionProductionWireTests
{
    public static TheoryData<Type> EventTypes => new()
    {
        typeof(BrokerAccountOperationAppliedEvent), typeof(StrategyExecutionHandoffStateSnapshottedEvent),
        typeof(StrategyCatalogSourceEvent), typeof(ParameterAssignmentChangedEvent), typeof(ParameterStartupChangedEvent),
        typeof(ParameterAssignmentCreatedEvent), typeof(ParameterStartupCreatedEvent)
    };

    [Theory]
    [MemberData(nameof(EventTypes))]
    public void Actual_queue_codec_ignores_durable_metadata_and_preserves_numbered_event_body(Type eventType)
    {
        var source = Create(eventType);
        var production = QueueOptions();
        var encoded = MessagePackSerializer.Serialize(eventType, source, production);
        var decoded = Assert.IsAssignableFrom<IEvent>(MessagePackSerializer.Deserialize(eventType, encoded, production));
        Assert.Equal(source.Id, decoded.Id);
        Assert.Equal(source.EventId, decoded.EventId);
        Assert.Equal(source.CommandId, decoded.CommandId);
        var standard = MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.None);
        Assert.Equal(MessagePackSerializer.Serialize(eventType, source, standard),
            MessagePackSerializer.Serialize(eventType, source, production.WithCompression(MessagePackCompression.None)));
        Assert.True(Assert.IsAssignableFrom<IRequireDurableProjection>(decoded).RequiresDurableProjection);
    }

    [Fact]
    public void Explicit_required_contract_class_properties_are_ignored_by_the_production_private_member_resolver()
    {
        var assemblies = new[] { typeof(BrokerAccountOperationAppliedEvent).Assembly,
            typeof(StrategyExecutionHandoffStateSnapshottedEvent).Assembly, typeof(StrategyCatalogSourceEvent).Assembly }.Distinct();
        var properties = assemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && typeof(IRequireDurableProjection).IsAssignableFrom(type))
            .SelectMany(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(property => property.Name.Contains("IRequireDurableProjection.", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(properties);
        Assert.All(properties, property => Assert.True(property.IsDefined(typeof(IgnoreMemberAttribute)),
            $"{property.DeclaringType?.FullName}.{property.Name} must not become a private durable wire slot."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Actual_broker_and_handoff_payloads_survive_jetstream_recreation_retry_and_duplicate_delivery(bool handoff)
    {
        await using var infrastructure = new IsolatedIntegrationInfrastructure("requiredownerwire", includeCql: false);
        await infrastructure.StartAsync();
        var source = Create(handoff ? typeof(StrategyExecutionHandoffStateSnapshottedEvent) : typeof(BrokerAccountOperationAppliedEvent));
        var owner = handoff ? "StrategyExecutionHandoffEventProjector" : "BrokerAccountEventProjector";
        var origin = new MessageOrigin(new(2026,11,4,14,30,0,TimeSpan.Zero), "backtesting/required-owner-wire",
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        MessageOrigins.Restore(source, origin);
        var original = MessagePackSerializer.Serialize(source.GetType(), source, QueueOptions());
        var options = new NatsJetStreamConsumerOptions { Url = infrastructure.NatsUrl };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var interval = TimeSpan.FromMilliseconds(25);
        await using (var producer = new NatsJSDurableReplayQueue(options))
        {
            await producer.PrepareAsync(owner, interval, deadline.Token);
            await producer.EnqueueAsync(owner, source, deadline.Token);
            await producer.EnqueueAsync(owner, source, deadline.Token);
        }
        var attempts = 0;
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var consumer = new NatsJSDurableReplayQueue(options);
        await consumer.DequeueAsync(owner, received =>
        {
            try
            {
                Assert.Equal(source.GetType(), received.GetType());
                Assert.Equal(original, MessagePackSerializer.Serialize(received.GetType(), received, QueueOptions()));
                Assert.Equal(origin, MessageOrigins.Get(received));
                if (Interlocked.Increment(ref attempts) == 1) throw new IOException("Injected delivery failure");
                settled.TrySetResult();
                return Task.FromResult(EventProjectorDeliveryResult.Completed);
            }
            catch (IOException) { throw; }
            catch (Exception error) { settled.TrySetException(error); throw; }
        }, deadline.Token);
        try
        {
            await consumer.StartAsync(owner, interval, deadline.Token);
            await settled.Task.WaitAsync(deadline.Token);
            await using var admin = new NatsClient(infrastructure.NatsUrl);
            var jetStream = admin.CreateJetStreamContext();
            while (true)
            {
                var process = await jetStream.GetConsumerAsync($"IFM_{owner}_PROCESS", $"{owner}-process-worker", deadline.Token);
                var replay = await jetStream.GetConsumerAsync($"IFM_{owner}_REPLAY", $"{owner}-replay-worker", deadline.Token);
                if (process.Info.NumPending == 0 && process.Info.NumAckPending == 0 &&
                    replay.Info.NumPending == 0 && replay.Info.NumAckPending == 0) break;
                await Task.Delay(10, deadline.Token);
            }
            Assert.Equal(2, attempts);
        }
        finally { await consumer.StopAsync(owner); }
        Assert.Equal(original, MessagePackSerializer.Serialize(source.GetType(), source, QueueOptions()));
    }

    static MessagePackSerializerOptions QueueOptions() => (MessagePackSerializerOptions)(typeof(NatsJSDurableReplayQueue)
        .GetField("MessagePackOptions", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null)
        ?? throw new InvalidOperationException("Actual queue codec settings are unavailable."));

    static IEvent Create(Type type)
    {
        var source = (IEvent)(Activator.CreateInstance(type) ?? throw new InvalidOperationException("Missing event constructor."));
        type.GetProperty(nameof(IEvent.Id))!.SetValue(source, Guid.NewGuid());
        type.GetProperty(nameof(IEvent.EventId))!.SetValue(source, 714L);
        type.GetProperty(nameof(IEvent.CommandId))!.SetValue(source, Guid.NewGuid());
        type.GetProperty(nameof(IEvent.ReceivedOn))!.SetValue(source, new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc));
        if (source is BrokerAccountOperationAppliedEvent account)
            source = account with { Operation = BrokerAccountOperation.RecordBrokerAccountSnapshot,
                EntityId = new("ISOLATED-REQUIRED-WIRE"), AggregateId = "BrokerAccount/ISOLATED-REQUIRED-WIRE",
                Subject = new(ActorType.Event, BrokerAccountChangedEvent.Actor, BrokerAccountOperationAppliedEvent.Verb, "ISOLATED-REQUIRED-WIRE"),
                BrokerAccountDefinition = new() { Id = new("ISOLATED-REQUIRED-WIRE"), Revision = 1,
                    Environment = TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator } };
        if (source is StrategyExecutionHandoffStateSnapshottedEvent handoff)
        {
            var id = new OrderExecutionId(new TradeOrderId(1,2,3), Guid.NewGuid());
            source = handoff with { EntityId = id, AggregateId = "StrategyExecutionHandoff/" + id.Format(),
                Definition = new() { Id = id, Revision = 1, Phase = StrategyExecutionHandoffPhase.Expired } };
        }
        return source;
    }
}
