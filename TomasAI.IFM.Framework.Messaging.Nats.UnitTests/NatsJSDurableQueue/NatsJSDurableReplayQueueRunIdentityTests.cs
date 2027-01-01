using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests.NatsJSDurableQueue;

public sealed class NatsJSDurableReplayQueueRunIdentityTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    [Fact]
    public async Task Equal_event_numbers_in_fresh_runs_are_not_deduplicated_across_runs()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
        await using var queue = new NatsJSDurableReplayQueue(transport, Timeout.InfiniteTimeSpan);
        var generation = Guid.NewGuid(); var a = Guid.NewGuid(); var b = Guid.NewGuid();
        await queue.EnqueueAsync("projector", Event(a, generation));
        await queue.EnqueueAsync("projector", Event(b, generation));
        var state = transport.Queues["projector"];
        Assert.Equal(2, state.ProcessPublishCount); Assert.Equal(2, state.ProcessMessageIds.Count);
        Assert.Contains($"run-{a:N}:generation-{generation:N}:projector:process:event-42", state.ProcessMessageIds.Keys);
        Assert.Contains($"run-{b:N}:generation-{generation:N}:projector:process:event-42", state.ProcessMessageIds.Keys);
        Assert.Equal(0, state.ProcessConsumerStarts);
    }
    [Fact]
    public async Task Same_run_generation_and_event_retries_keep_one_deduplication_identity()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
        await using var queue = new NatsJSDurableReplayQueue(transport, Timeout.InfiniteTimeSpan);
        var run = Guid.NewGuid(); var generation = Guid.NewGuid();
        await queue.EnqueueAsync("projector", Event(run, generation));
        await queue.EnqueueAsync("projector", Event(run, generation));
        Assert.Equal(2, transport.Queues["projector"].ProcessPublishAttempts);
        Assert.Equal(1, transport.Queues["projector"].ProcessPublishCount);
    }
    [Fact]
    public async Task Original_generation_is_part_of_the_process_identity()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
        await using var queue = new NatsJSDurableReplayQueue(transport, Timeout.InfiniteTimeSpan);
        var run = Guid.NewGuid();
        await queue.EnqueueAsync("projector", Event(run, Guid.NewGuid()));
        await queue.EnqueueAsync("projector", Event(run, Guid.NewGuid()));
        Assert.Equal(2, transport.Queues["projector"].ProcessPublishCount);
    }
    [Fact]
    public async Task Normal_unscoped_event_ids_keep_the_existing_exact_key()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
        await using var queue = new NatsJSDurableReplayQueue(transport, Timeout.InfiniteTimeSpan);
        await queue.EnqueueAsync("projector", Event(null, null));
        Assert.Equal("projector:process:event-42", transport.Queues["projector"].LastProcessMessageId);
    }
    static SampleEvent Event(Guid? run, Guid? generation)
    {
        var value = new SampleEvent { Id = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00"), EventId = 42,
            CommandId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), AggregateId = "same-financial-source", ReceivedOn = At.UtcDateTime };
        if (run is not null) MessageOrigins.Restore(value, new MessageOrigin(At, "backtesting/" + run.Value.ToString("N"), run, generation));
        return value;
    }
}
