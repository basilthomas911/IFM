using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class BacktestingNatsBindingTests
{
    [Fact]
    public async Task Isolated_qualification_route_is_selected_once_without_touching_the_default_server()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        await using var connection = new NatsConnectionManager();
        var options = new BacktestingNatsOptions(generation, Clock(generation), connection, null,
            BacktestingNatsOptions.IsolatedQualificationUrl);
        Assert.Equal("nats://127.0.0.1:14223", options.Url);
        Assert.Throws<InvalidOperationException>(() => options.Url = BacktestingNatsOptions.DedicatedUrl);
        Assert.Throws<InvalidOperationException>(() => new BacktestingNatsOptions(generation, Clock(generation),
            connection, null, "nats://127.0.0.1:4222"));
        Assert.Throws<InvalidOperationException>(() => BacktestingNatsOptions.RequireDedicatedUrl("nats://localhost:14223"));
        Assert.Throws<InvalidOperationException>(() => BacktestingNatsOptions.RequireDedicatedUrl("nats://user:secret@127.0.0.1:14223"));
    }

    [Fact]
    public async Task WorkerTrafficPassesNormalEnforcedAdmissionWithoutRelaxingRequestReplySemantics()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        await using var connection = new NatsConnectionManager();
        var options = new BacktestingNatsOptions(generation, Clock(generation), connection);
        var admission = new TomasAI.IFM.Shared.EventModelActor.ActorAdmissionOptions
            { Mode = TomasAI.IFM.Shared.EventModelActor.ActorAdmissionMode.Enforce };
        var consumer = new NatsConsumerOptions { Url = options.Url, FireAndForgetTraffic = options.FireAndForgetTraffic };
        consumer.Validate(admission);
        consumer.FireAndForgetTraffic[TomasAI.IFM.Shared.EventModelActor.ActorType.Command] = CoreNatsTrafficClass.Optional;
        Assert.Throws<InvalidOperationException>(() => consumer.Validate(admission));
    }
    static ReplayTimeProvider Clock(ReplayGeneration generation) => new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), generation);

    [Fact]
    public async Task Every_options_interface_refuses_Development_endpoints_and_serialization_contains_no_runtime_services()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        await using var connection = new NatsConnectionManager();
        var options = new BacktestingNatsOptions(generation, Clock(generation), connection);
        Assert.Throws<InvalidOperationException>(() => ((INatsProducerOptions)options).Url = "nats://127.0.0.1:4222");
        Assert.Throws<InvalidOperationException>(() => ((INatsConsumerOptions)options).Url = "nats://localhost:4222");
        Assert.Throws<InvalidOperationException>(() => ((INatsJetStreamProducerOptions)options).Url = "nats://user:password@127.0.0.1:14222");
        Assert.Throws<InvalidOperationException>(() => ((INatsJetStreamConsumerOptions)options).Url = "nats://127.0.0.1:14223");
        Assert.Equal(BacktestingNatsOptions.DedicatedUrl, options.Url);
        var json = JsonSerializer.Serialize(options);
        Assert.DoesNotContain("ConnectionManager", json); Assert.DoesNotContain("BusinessClock", json);
        Assert.DoesNotContain("Password", json); Assert.DoesNotContain("AuthOpts", json);
    }

    [Fact]
    public async Task Core_and_durable_producers_and_consumers_borrow_one_owner_without_disposing_it()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        await using var connection = new NatsConnectionManager();
        var options = new BacktestingNatsOptions(generation, Clock(generation), connection);
        await new NatsActorProducer(options, NullLogger.Instance).DisposeAsync();
        Assert.Null(await connection.ProbeAsync());
        await new NatsJetStreamActorProducer(options, NullLogger<NatsJetStreamActorProducer>.Instance).DisposeAsync();
        Assert.Null(await connection.ProbeAsync());
        await new NatsActorConsumer(options, NullLogger.Instance).DisposeAsync();
        Assert.Null(await connection.ProbeAsync());
        await new NatsJetStreamActorConsumer(options, NullLogger.Instance).DisposeAsync();
        Assert.Null(await connection.ProbeAsync());
        await new TomasAI.IFM.Framework.Messaging.Nats.NatsJSDurableReplayQueue(options).DisposeAsync();
        Assert.Null(await connection.ProbeAsync());
    }

    [Fact]
    public async Task Foreign_clock_or_connection_override_is_rejected_during_construction_before_connecting()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1);
        await using var connection = new NatsConnectionManager(); await using var foreign = new NatsConnectionManager();
        var options = new BacktestingNatsOptions(generation, Clock(generation), connection);
        Assert.Throws<InvalidOperationException>(() => new NatsActorProducer(options, NullLogger.Instance, timeProvider: TimeProvider.System));
        Assert.Throws<InvalidOperationException>(() => new NatsActorConsumer(options, NullLogger.Instance, connectionManager: foreign));
        Assert.Throws<InvalidOperationException>(() => new NatsJetStreamActorProducer(options, NullLogger<NatsJetStreamActorProducer>.Instance, connectionManager: foreign));
        Assert.Throws<InvalidOperationException>(() => new BacktestingNatsOptions(generation, Clock(new(Guid.NewGuid(), 1)), connection));
        Assert.Throws<InvalidOperationException>(() => new TomasAI.IFM.Framework.Messaging.Nats.NatsJSDurableReplayQueue(options, foreign));
    }

    [Fact]
    public async Task Worker_delivery_cannot_disable_owned_payloads_or_bind_an_equivalent_foreign_clock()
    {
        var generation = new ReplayGeneration(Guid.NewGuid(), 1); var clock = Clock(generation);
        await using var connection = new NatsConnectionManager();
        var registry = new ReplayCausalWorkRegistry(clock, new(generation));
        var options = new BacktestingNatsOptions(generation, clock, connection, registry);
        Assert.Same(registry, ((INatsRuntimeBinding)options).ReplayWork);
        Assert.Throws<InvalidOperationException>(() => options.UseOwnedCommandPayloads = false);
        Assert.Throws<InvalidOperationException>(() => options.UseOwnedQueryPayloads = false);
        Assert.Throws<InvalidOperationException>(() => options.UseOwnedRealtimePayloads = false);
        Assert.Throws<InvalidOperationException>(() => options.UseOwnedEventPayloads = false);
        Assert.Throws<InvalidOperationException>(() => new BacktestingNatsOptions(generation, Clock(generation), connection, registry));
        Assert.DoesNotContain("ReplayWork", JsonSerializer.Serialize(options));
    }
}
