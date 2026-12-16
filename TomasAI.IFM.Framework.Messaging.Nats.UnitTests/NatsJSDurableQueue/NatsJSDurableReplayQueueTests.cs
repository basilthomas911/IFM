using FluentAssertions;
using System.Diagnostics;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests.NatsJSDurableQueue;

public sealed class NatsJSDurableReplayQueueTests
{
    static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(3);
    static readonly Task<EventProjectorDeliveryResult> CompletedDelivery =
        Task.FromResult(EventProjectorDeliveryResult.Completed);

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Process_and_replay_continue_delivery_trace_without_inheriting_worker_startup_context()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ActorTrace.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(listener);
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var observed = new System.Collections.Concurrent.ConcurrentQueue<ActivityContext>();
        var calls = 0;
        await queue.DequeueAsync("traced", _ =>
        {
            observed.Enqueue(Activity.Current?.Context ?? default);
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("Replay the traced delivery.");
            return CompletedDelivery;
        });
        using (new Activity("worker.start").SetIdFormat(ActivityIdFormat.W3C).Start())
            await queue.StartAsync("traced", TimeSpan.FromSeconds(30));

        ActivityContext parent;
        using (var root = new Activity("delivery.root").SetIdFormat(ActivityIdFormat.W3C).Start())
        {
            parent = root.Context;
            await queue.EnqueueAsync("traced", SampleData.Event("traced"));
        }
        await EventuallyAsync(() => transport.Queues["traced"].LastReplayMessage?.AckCount == 1);
        observed.Should().HaveCount(2);
        observed.Should().OnlyContain(context => context.TraceId == parent.TraceId);
        observed.Should().OnlyContain(context => context.SpanId != parent.SpanId);

        var previous = Activity.Current;
        Activity.Current = null;
        try
        {
            await queue.EnqueueAsync("traced", SampleData.Event("untraced"));
            await EventuallyAsync(() => transport.Queues["traced"].LastProcessMessage?.AckCount == 1);
        }
        finally { Activity.Current = previous; }
        observed.Last().Should().Be(default(ActivityContext));
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task PrepareAsync_creates_deterministic_configuration_without_starting_workers()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);

        await queue.PrepareAsync("Fund.Projector", TimeSpan.FromSeconds(10));

        var settings = transport.Queues["Fund.Projector"].Settings;
        settings.Names.ProcessStream.Should().Be("IFM_Fund_Projector_PROCESS");
        settings.Names.ProcessSubject.Should().Be("ifm.projector.Fund_Projector.process");
        settings.Names.ProcessConsumer.Should().Be("Fund_Projector-process-worker");
        settings.Names.ReplayStream.Should().Be("IFM_Fund_Projector_REPLAY");
        settings.Names.ReplaySubject.Should().Be("ifm.projector.Fund_Projector.replay");
        settings.Names.ReplayConsumer.Should().Be("Fund_Projector-replay-worker");
        settings.MaxReplayAttempts.Should().Be(3);
        settings.Backoff.Should().Equal(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40));
        transport.Queues["Fund.Projector"].ProcessConsumerStarts.Should().Be(0);
        transport.Queues["Fund.Projector"].ReplayConsumerStarts.Should().Be(0);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Enqueue_before_start_is_durable_but_not_consumed_until_explicit_start()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.PrepareAsync("projector", TimeSpan.FromSeconds(30));
        await queue.DequeueAsync("projector", _ =>
        {
            Interlocked.Increment(ref calls);
            return CompletedDelivery;
        });

        await queue.EnqueueAsync("projector", SampleData.Event("staged"));
        await Task.Delay(50);

        calls.Should().Be(0);
        transport.Queues["projector"].ProcessPublishCount.Should().Be(1);
        transport.Queues["projector"].ProcessConsumerStarts.Should().Be(0);
        transport.Queues["projector"].ReplayConsumerStarts.Should().Be(0);

        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await EventuallyAsync(() => calls == 1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Enqueue_processes_and_acknowledges_a_successful_event()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        SampleEvent? processed = null;
        await queue.DequeueAsync("projector", domainEvent =>
        {
            processed = (SampleEvent)domainEvent;
            return CompletedDelivery;
        });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await queue.EnqueueAsync("projector", SampleData.Event("success"));

        await EventuallyAsync(() => processed?.Value == "success");
        var state = transport.Queues["projector"];
        state.ReplayPublishCount.Should().Be(0);
        state.LastProcessMessage!.AckCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Process_failure_is_published_to_replay_then_process_message_is_acked()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("process failed");
            return CompletedDelivery;
        });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => calls == 2);
        var state = transport.Queues["projector"];
        state.ReplayPublishCount.Should().Be(1);
        state.LastProcessMessage!.AckCount.Should().Be(1);
        state.LastReplayMessage!.AckCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Typed_deferral_moves_to_replay_and_releases_process_admission()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", domainEvent =>
        {
            if (Interlocked.Increment(ref calls) < 3)
                return Task.FromResult(EventProjectorDeliveryResult.Deferred("stream-order"));
            return CompletedDelivery;
        });
        await queue.StartAsync("projector", TimeSpan.FromMilliseconds(1));

        await queue.EnqueueAsync("projector", SampleData.Event("ordered"));

        await EventuallyAsync(() => calls == 3);
        var state = transport.Queues["projector"];
        state.ReplayPublishCount.Should().Be(1);
        state.LastProcessMessage!.NakCount.Should().Be(0);
        state.LastProcessMessage.AckCount.Should().Be(1);
        state.LastReplayMessage!.NakCount.Should().Be(1);
        state.LastReplayMessage.AckCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Replay_publish_failure_naks_process_message_and_worker_completes_the_handoff_on_redelivery()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", _ =>
        {
            if (Interlocked.Increment(ref calls) <= 2)
                throw new InvalidOperationException("process failed");
            return CompletedDelivery;
        });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));
        var state = transport.Queues["projector"];
        state.ReplayPublishFailuresRemaining = 1;

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => calls == 3 && state.LastReplayMessage?.AckCount == 1);
        state.ProcessConsumerStarts.Should().Be(1);
        state.ReplayPublishAttempts.Should().Be(2);
        state.ReplayPublishCount.Should().Be(1);
        state.ReplayMessageIds.Should().ContainSingle();
        state.LastProcessMessage!.DeliveryCount.Should().Be(2);
        state.LastProcessMessage.NakCount.Should().Be(1);
        state.LastProcessMessage.AckCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Process_ack_failure_after_replay_publish_reuses_replay_message_id_on_redelivery()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        queue.SetMaxReplayAttemps("projector", 1);
        var terminalCalls = 0;
        queue.SetMaxAttemptsReachedAction("projector", _ =>
        {
            Interlocked.Increment(ref terminalCalls);
            return CompletedDelivery;
        });
        await queue.DequeueAsync("projector", _ => throw new InvalidOperationException("projection failed"));
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));
        var state = transport.Queues["projector"];
        state.ProcessAckFailuresRemaining = 1;

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => terminalCalls == 1
            && state.LastProcessMessage?.AckCount == 1
            && state.LastReplayMessage?.AckCount == 1);
        state.LastProcessMessage!.AckAttempts.Should().Be(2);
        state.LastProcessMessage.NakCount.Should().Be(1);
        state.LastProcessMessage.DeliveryCount.Should().Be(2);
        state.ReplayPublishAttempts.Should().Be(2);
        state.ReplayPublishCount.Should().Be(1);
        state.ReplayMessageIds.Should().ContainSingle();
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Repeated_enqueue_of_same_event_uses_one_process_message_id()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", _ =>
        {
            Interlocked.Increment(ref calls);
            return CompletedDelivery;
        });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));
        var domainEvent = SampleData.Event();

        await queue.EnqueueAsync("projector", domainEvent);
        await queue.EnqueueAsync("projector", domainEvent);

        await EventuallyAsync(() => calls == 1);
        await Task.Delay(50);
        var state = transport.Queues["projector"];
        calls.Should().Be(1);
        state.ProcessPublishAttempts.Should().Be(2);
        state.ProcessPublishCount.Should().Be(1);
        state.ProcessMessageIds.Should().ContainSingle();
        state.LastProcessMessageId.Should().Be($"projector:process:event-{domainEvent.EventId}");
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Replay_failure_is_nakd_until_a_later_attempt_succeeds()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", _ =>
        {
            if (Interlocked.Increment(ref calls) < 3)
                throw new InvalidOperationException("retry");
            return CompletedDelivery;
        });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => calls == 3);
        var state = transport.Queues["projector"];
        state.ReplayPublishCount.Should().Be(1);
        state.LastReplayMessage!.NakCount.Should().Be(1);
        state.LastReplayMessage.AckCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Replay_at_max_delivery_invokes_terminal_action_and_acknowledges()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        queue.SetMaxReplayAttemps("projector", 2);
        var terminalCalls = 0;
        queue.SetMaxAttemptsReachedAction("projector", _ =>
        {
            Interlocked.Increment(ref terminalCalls);
            return CompletedDelivery;
        });
        await queue.DequeueAsync("projector", _ => throw new InvalidOperationException("always fails"));
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => terminalCalls == 1
            && transport.Queues["projector"].LastReplayMessage?.AckCount == 1);
        await Task.Delay(50);
        terminalCalls.Should().Be(1);
        transport.Queues["projector"].LastReplayMessage!.NakCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Typed_terminal_deferral_naks_without_throwing_and_retries_terminal_action()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        queue.SetMaxReplayAttemps("projector", 1);
        var terminalCalls = 0;
        queue.SetMaxAttemptsReachedAction("projector", _ =>
        {
            var result = Interlocked.Increment(ref terminalCalls) == 1
                ? EventProjectorDeliveryResult.Deferred("failure-budget-not-exhausted")
                : EventProjectorDeliveryResult.Completed;
            return Task.FromResult(result);
        });
        await queue.DequeueAsync("projector", _ => throw new InvalidOperationException("always fails"));
        await queue.StartAsync("projector", TimeSpan.FromMilliseconds(1));

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => terminalCalls == 2
            && transport.Queues["projector"].LastReplayMessage?.AckCount == 1);
        var replayMessage = transport.Queues["projector"].LastReplayMessage!;
        replayMessage.NakCount.Should().Be(1);
        replayMessage.AckCount.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Unreadable_replay_envelope_remains_unacknowledged_after_retry_limit()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        queue.SetMaxReplayAttemps("projector", 2);
        await queue.DequeueAsync("projector", _ => CompletedDelivery);
        await queue.StartAsync("projector", TimeSpan.FromMilliseconds(1));
        var state = transport.Queues["projector"];
        var poisonMessage = new FakeNatsJSDurableQueueTransport.FakeMessage(
            [0xc1],
            state.Replay.Writer);

        await state.Replay.Writer.WriteAsync(poisonMessage);

        await EventuallyAsync(() => poisonMessage.NakCount >= 2);
        poisonMessage.AckCount.Should().Be(0);
        state.ReplayConsumerStarts.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Failed_terminal_action_retries_until_terminal_handling_succeeds()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        queue.SetMaxReplayAttemps("projector", 1);
        var terminalCalls = 0;
        queue.SetMaxAttemptsReachedAction("projector", _ =>
        {
            if (Interlocked.Increment(ref terminalCalls) == 1)
                throw new InvalidOperationException("terminal handling failed");
            return CompletedDelivery;
        });
        await queue.DequeueAsync("projector", _ => throw new InvalidOperationException("projection failed"));
        await queue.StartAsync("projector", TimeSpan.FromMilliseconds(1));

        await queue.EnqueueAsync("projector", SampleData.Event());

        var state = transport.Queues["projector"];
        await EventuallyAsync(() => terminalCalls >= 2
            && state.LastReplayMessage?.AckCount == 1);
        state.LastReplayMessage!.NakCount.Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Projector_state_and_handlers_are_isolated_by_projector_name()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var first = new List<string>();
        var second = new List<string>();
        await queue.DequeueAsync("first", e => { first.Add(((SampleEvent)e).Value); return CompletedDelivery; });
        await queue.DequeueAsync("second", e => { second.Add(((SampleEvent)e).Value); return CompletedDelivery; });
        await queue.StartAsync("first", TimeSpan.FromSeconds(30));
        await queue.StartAsync("second", TimeSpan.FromSeconds(30));
        queue.SetMaxReplayAttemps("first", 2);
        queue.SetMaxReplayAttemps("second", 5);

        await queue.EnqueueAsync("first", SampleData.Event("one"));
        await queue.EnqueueAsync("second", SampleData.Event("two"));

        await EventuallyAsync(() => first.Count == 1 && second.Count == 1);
        first.Should().Equal("one");
        second.Should().Equal("two");
        queue.GetMaxReplayAttemps("first").Should().Be(2);
        queue.GetMaxReplayAttemps("second").Should().Be(5);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task Configuration_respects_overwrite_false()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        queue.SetMaxReplayAttemps("projector", 4, overwrite: false);
        queue.SetMaxReplayAttemps("projector", 8, overwrite: false);

        queue.GetMaxReplayAttemps("projector").Should().Be(4);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task Enqueue_restarts_both_workers_after_idle_timeout()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport, TimeSpan.FromMilliseconds(80));
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", _ => { Interlocked.Increment(ref calls); return CompletedDelivery; });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));
        await EventuallyAsync(() => transport.Queues["projector"].ProcessConsumerStarts == 1);
        await Task.Delay(180);

        await queue.EnqueueAsync("projector", SampleData.Event());

        await EventuallyAsync(() => calls == 1);
        transport.Queues["projector"].ProcessConsumerStarts.Should().BeGreaterThan(1);
        transport.Queues["projector"].ReplayConsumerStarts.Should().BeGreaterThan(1);
    }

    [Fact]
    public async Task Arrival_during_idle_cleanup_restarts_consumption_without_waiting_for_another_signal()
    {
        var transport = new FakeNatsJSDurableQueueTransport { CancellationCleanupDelay = TimeSpan.FromMilliseconds(250) };
        await using var queue = CreateQueue(transport,TimeSpan.FromMilliseconds(80));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await queue.DequeueAsync("projector",_ => { completion.TrySetResult(); return CompletedDelivery; });
        await queue.StartAsync("projector",TimeSpan.FromSeconds(30));
        await Task.Delay(130);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await queue.EnqueueAsync("projector",SampleData.Event());
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(1));
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
    }

    [TomasAI.IFM.Framework.Messaging.Nats.UnitTests.RealtimeBrokerTheory]
    [InlineData(true)]
    public async Task Committed_queue_delivers_while_recovery_queue_is_blocked(bool enabled)
    {
        enabled.Should().BeTrue();
        await using var queue = new NatsJSDurableReplayQueue(new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsJetStreamConsumerOptions
            { Url = Environment.GetEnvironmentVariable("IFM_TEST_REALTIME_NATS")! });
        var recovery = "history_" + Guid.NewGuid().ToString("N");
        var committed = recovery + "_Committed";
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await queue.DequeueAsync(recovery,async _ => { entered.TrySetResult(); await blocked.Task; return EventProjectorDeliveryResult.Completed; });
        await queue.DequeueAsync(committed,_ => { delivered.TrySetResult(); return CompletedDelivery; });
        await queue.StartAsync(recovery,TimeSpan.FromSeconds(30));
        await queue.StartAsync(committed,TimeSpan.FromSeconds(30));
        try
        {
            await queue.EnqueueAsync(recovery,SampleData.Event());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            for(var i=0;i<20;i++) await queue.EnqueueAsync(recovery,SampleData.Event());
            var timer=Stopwatch.StartNew();
            await queue.EnqueueAsync(committed,SampleData.Event());
            await delivered.Task.WaitAsync(TimeSpan.FromSeconds(1));
            timer.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
            blocked.Task.IsCompleted.Should().BeFalse();
        }
        finally { blocked.TrySetResult(); }
    }

    [TomasAI.IFM.Framework.Messaging.Nats.UnitTests.RealtimeBrokerTheory]
    [InlineData(true)]
    public async Task Actual_broker_delivers_promptly_after_more_than_two_minutes_without_signals(bool enabled)
    {
        enabled.Should().BeTrue();
        await using var queue = new NatsJSDurableReplayQueue(new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsJetStreamConsumerOptions
            { Url = Environment.GetEnvironmentVariable("IFM_TEST_REALTIME_NATS")! });
        var name = "sparse_" + Guid.NewGuid().ToString("N");
        var arrivals = System.Threading.Channels.Channel.CreateUnbounded<long>();
        await queue.DequeueAsync(name,_ => { arrivals.Writer.TryWrite(Stopwatch.GetTimestamp()); return CompletedDelivery; });
        await queue.StartAsync(name,TimeSpan.FromSeconds(30));
        await queue.EnqueueAsync(name,SampleData.Event());
        await arrivals.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(TimeSpan.FromSeconds(125));
        var submitted = Stopwatch.GetTimestamp();
        await queue.EnqueueAsync(name,SampleData.Event());
        var arrived = await arrivals.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1));
        Stopwatch.GetElapsedTime(submitted,arrived).Should().BeLessThan(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Production_consumers_remain_subscribed_across_sparse_signals()
    {
        NatsJSDurableReplayQueue.DefaultIdleTimeout.Should().Be(Timeout.InfiniteTimeSpan);
        var transport = new FakeNatsJSDurableQueueTransport();
        await using var queue = CreateQueue(transport,NatsJSDurableReplayQueue.DefaultIdleTimeout);
        var calls = 0;
        await queue.DequeueAsync("projector",_ => { Interlocked.Increment(ref calls); return CompletedDelivery; });
        await queue.StartAsync("projector",TimeSpan.FromSeconds(30));
        await queue.EnqueueAsync("projector",SampleData.Event());
        await EventuallyAsync(() => calls == 1);
        await Task.Delay(200);
        await queue.EnqueueAsync("projector",SampleData.Event());
        await EventuallyAsync(() => calls == 2);
        transport.Queues["projector"].ProcessConsumerStarts.Should().Be(1);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task StopAsync_disables_consumption_until_explicit_restart()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);
        var calls = 0;
        await queue.DequeueAsync("projector", _ => { Interlocked.Increment(ref calls); return CompletedDelivery; });
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await queue.StopAsync("projector");
        await queue.EnqueueAsync("projector", SampleData.Event());

        await Task.Delay(50);
        calls.Should().Be(0);
        transport.Queues["projector"].ProcessConsumerStarts.Should().Be(1);
        await queue.StartAsync("projector", TimeSpan.FromSeconds(30));

        await EventuallyAsync(() => calls == 1);
        transport.Queues["projector"].ProcessConsumerStarts.Should().Be(2);
        transport.Queues["projector"].ReplayConsumerStarts.Should().Be(2);
    }

    [Fact]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
    public async Task StopAsync_after_queue_disposal_is_an_idempotent_no_op()
    {
        var transport = new FakeNatsJSDurableQueueTransport();
        var queue = CreateQueue(transport);
        await queue.DequeueAsync("projector", _ => CompletedDelivery);
        await queue.DisposeAsync();

        Func<Task> stop = () => queue.StopAsync("projector");

        await stop.Should().NotThrowAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1707",Justification="Keep descriptive xUnit test names consistent with the repository test convention.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2000",Justification="The test deliberately exercises transferred resource ownership and explicit disposal assertions.")]
    public async Task SetMaxReplayAttempts_rejects_non_positive_values(int value)
    {
        var transport = new FakeNatsJSDurableQueueTransport();
var queue = CreateQueue(transport);
await using var queueDisposal = queue.ConfigureAwait(true);

        var action = () => queue.SetMaxReplayAttemps("projector", value);

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    static NatsJSDurableReplayQueue CreateQueue(
        FakeNatsJSDurableQueueTransport transport,
        TimeSpan? idleTimeout = null) =>
        new(transport, idleTimeout ?? TimeSpan.FromMinutes(2));

    static async Task EventuallyAsync(Func<bool> condition)
    {
        var expires = DateTime.UtcNow + TestTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= expires)
                throw new TimeoutException("The expected asynchronous condition was not reached.");
            await (Task.Delay(10)).ConfigureAwait(true);
        }
    }
}
