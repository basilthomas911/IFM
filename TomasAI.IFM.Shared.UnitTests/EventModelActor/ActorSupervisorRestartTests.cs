using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NATS.Client.Core;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests.EventModelActor;

public sealed class ActorSupervisorRestartTests
{
    [Theory]
    [InlineData("channel")]
    [InlineData("mpsc")]
    [InlineData("spsc")]
    public async Task Actor_wide_idle_wait_retains_a_scheduled_empty_mailbox_until_its_handler_finishes(string kind)
    {
        var container = new Mock<IContainerInstance>();
        container.Setup(value => value.Resolve<IActorThreadQueue>()).Returns(() => kind switch
        {
            "mpsc" => new ActorThreadQueueMpscRing(4),
            "spsc" => new ActorThreadQueueSpscRing(4),
            _ => new ActorThreadQueueV2(4)
        });
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(value => value.Container).Returns(container.Object);
        var queues = new ActorThreadQueues(supervisor.Object);
        var queue = queues.GetThreadQueue(new(ActorType.Command, "StopRace", "last-message"));
        var scheduled = (IScheduledActorThreadQueue)queue;
        // Reproduce the handoff after the last dequeue, before processing metrics
        // are published. The scheduler still owns the handler's drain slot.
        scheduled.TrySchedule().Should().BeTrue();
        queue.Count.Should().Be(0);
        (await queues.WaitForIdleAsync(TimeSpan.FromMilliseconds(30))).Should().BeFalse();
        scheduled.CompleteDrain().Should().BeFalse();
        (await queues.WaitForIdleAsync(TimeSpan.FromSeconds(1))).Should().BeTrue();
        queue.Stop();
    }

    [Fact]
    public async Task Quiescence_stops_event_ingress_but_retains_command_consumers_during_accepted_handler()
    {
        await using var fixture = new Fixture(TimeSpan.Zero);
        var commandConsumer = new Mock<IActorConsumer>();
        var eventConsumer = new Mock<IJSActorConsumer>();
        fixture.Supervisor.AddConsumer(ActorType.Command, commandConsumer.Object);
        fixture.Supervisor.AddConsumer(ActorType.Event, eventConsumer.Object);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Actor.ProcessingGate = release.Task;
        (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(new Message(1))).Should().BeTrue();
        await fixture.Actor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var drain = fixture.Supervisor.QuiesceAsync(TimeSpan.FromSeconds(3)).AsTask();
        eventConsumer.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
        commandConsumer.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Never);
        drain.IsCompleted.Should().BeFalse();
        release.SetResult();
        (await drain).Should().BeTrue();
        fixture.Actor.Processed.Should().Equal(1);
        commandConsumer.Verify(value => value.StopAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stop_before_Application_activation_returns_held_delivery_without_executing_business(bool bootstrapComplete)
    {
        await using var fixture = new Fixture(TimeSpan.Zero);
        var bootstrap = ActorSystemBootstrap.For(fixture.Supervisor);
        bootstrap.RequireCoordinatedStartup();
        if (bootstrapComplete) bootstrap.Complete();
        var message = new Message(1);
        (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();
        await fixture.Supervisor.StopAsync(fixture.Actor.Id).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        fixture.Actor.Processed.Should().BeEmpty();
        message.DisposeCount.Should().Be(1);
        message.CompletionCount.Should().Be(1);
        message.DeliverySucceeded.Should().BeFalse();
        bootstrap.BusinessIsActive.Should().BeFalse();
        fixture.Actor.Mailbox.ThreadQueues.Count.Should().BeGreaterThan(0);
        fixture.Actor.Mailbox.ThreadQueues.GetThreadQueue(fixture.ThreadId).Count.Should().Be(0);
        fixture.Actor.Mailbox.ThreadQueues.IsAccepting.Should().BeFalse();
        bootstrap.Complete();
        await bootstrap.ActivateAsync(default);
        fixture.Actor.Processed.Should().BeEmpty();
    }

    [Fact]
    public async Task Activated_actor_shutdown_still_processes_all_accepted_work()
    {
        await using var fixture = new Fixture(TimeSpan.FromMilliseconds(2));
        var bootstrap = ActorSystemBootstrap.For(fixture.Supervisor);
        bootstrap.RequireCoordinatedStartup(); bootstrap.Complete();
        await bootstrap.ActivateAsync(default);
        var messages = Enumerable.Range(0, 20).Select(value => new Message(value)).ToArray();
        foreach (var message in messages) (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();
        await fixture.Supervisor.StopAsync(fixture.Actor.Id).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        fixture.Actor.Processed.Should().BeEquivalentTo(Enumerable.Range(0, 20));
        messages.Should().OnlyContain(message => message.DeliverySucceeded && message.DisposeCount == 1 && message.CompletionCount == 1);
    }
    [Fact]
    public async Task Restart_drains_all_accepted_work_then_fences_generation_and_reopens_admission()
    {
        await using var fixture = new Fixture(TimeSpan.FromMilliseconds(2));
        var messages = Enumerable.Range(0, 32).Select(value => new Message(value)).ToArray();
        foreach (var message in messages)
            (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();

        var restarted = await fixture.Supervisor.RestartAsync(
            fixture.ThreadId, expectedGeneration: 1, TimeSpan.FromSeconds(5));

        restarted.Should().BeTrue();
        fixture.Actor.Processed.Should().BeEquivalentTo(Enumerable.Range(0, 32));
        messages.Should().OnlyContain(message => message.DisposeCount == 1 && message.DeliverySucceeded);
        fixture.Actor.Mailbox.ThreadQueues.GetGeneration(fixture.ThreadId).Should().Be(2);
        fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId).Should().BeTrue();
    }

    [Fact]
    public async Task Stale_generation_is_rejected_without_closing_admission()
    {
        await using var fixture = new Fixture(TimeSpan.Zero);
        fixture.Actor.Mailbox.ThreadQueues.GetThreadQueue(fixture.ThreadId);

        var restarted = await fixture.Supervisor.RestartAsync(
            fixture.ThreadId, expectedGeneration: 2, TimeSpan.FromSeconds(1));

        restarted.Should().BeFalse();
        fixture.Actor.Mailbox.ThreadQueues.GetGeneration(fixture.ThreadId).Should().Be(1);
        fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId).Should().BeTrue();
    }

    [Fact]
    public async Task Drain_timeout_preserves_accepted_work_and_quarantines_admission()
    {
        await using var fixture = new Fixture(TimeSpan.FromMilliseconds(250));
        var message = new Message(1);
        (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();

        var restarted = await fixture.Supervisor.RestartAsync(
            fixture.ThreadId, expectedGeneration: 1, TimeSpan.FromMilliseconds(25));

        restarted.Should().BeFalse();
        fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId).Should().BeFalse();
        fixture.Actor.Mailbox.ThreadQueues.GetGeneration(fixture.ThreadId).Should().Be(1);
        await fixture.Actor.Completed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await message.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        message.DisposeCount.Should().Be(1);
        message.DeliverySucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task Retire_drains_work_fences_generation_and_keeps_admission_closed()
    {
        await using var fixture = new Fixture(TimeSpan.FromMilliseconds(2));
        var messages = Enumerable.Range(0, 8).Select(value => new Message(value)).ToArray();
        foreach (var message in messages)
            (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();

        var retired = await fixture.Supervisor.RetireAsync(
            fixture.ThreadId, expectedGeneration: 1, TimeSpan.FromSeconds(5));

        retired.Should().BeTrue();
        messages.Should().OnlyContain(message => message.DisposeCount == 1 && message.DeliverySucceeded);
        fixture.Actor.Mailbox.ThreadQueues.GetGeneration(fixture.ThreadId).Should().Be(2);
        fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId).Should().BeFalse();
    }

    [Fact]
    public async Task Cancellation_keeps_accepted_work_and_requires_explicit_resume()
    {
        await using var fixture = new Fixture(TimeSpan.Zero);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Actor.ProcessingGate = release.Task;
        (await fixture.Actor.Mailbox.ThreadQueues.WriteAsync(new Message(1))).Should().BeTrue();
        await fixture.Actor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        using var cancellation = new CancellationTokenSource();
        var restart = fixture.Supervisor.RestartAsync(fixture.ThreadId, 1, TimeSpan.FromSeconds(2), cancellation.Token).AsTask();
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            while (fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId))
                await Task.Delay(1, deadline.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restart);
            fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId).Should().BeFalse();
        }
        finally { release.TrySetResult(); }
        await fixture.Actor.Completed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await fixture.Supervisor.ResumeAsync(fixture.ThreadId);
        fixture.Actor.Mailbox.ThreadQueues.IsAdmissionOpen(fixture.ThreadId).Should().BeTrue();
    }

    [Fact]
    public async Task Stopping_rejections_are_excluded_from_capacity_rejections()
    {
        await using var fixture = new Fixture(TimeSpan.Zero);
        fixture.Actor.Mailbox.ThreadQueues.GetThreadQueue(fixture.ThreadId);
        fixture.Actor.Mailbox.ThreadQueues.PauseAdmission(fixture.ThreadId);
        var result = fixture.Actor.Mailbox.ThreadQueues.TryAdmit(new Message(1), new Message(1).Subject);
        result.Reason.Should().Be(ActorAdmissionReason.Stopping);
        fixture.Actor.Mailbox.Metrics.TryGetMailboxSnapshot(fixture.ThreadId, out var snapshot).Should().BeTrue();
        snapshot!.Rejected.Should().Be(1);
        snapshot.CapacityRejected.Should().Be(0);
    }

    sealed class Fixture : IAsyncDisposable
    {
        public ActorSupervisor Supervisor { get; }
        public RecordingActor Actor { get; }
        public ActorThreadId ThreadId { get; }

        public Fixture(TimeSpan delay)
        {
            var container = new Mock<IContainerInstance>();
            container.Setup(value => value.Resolve<IActorThreadQueue>()).Returns(() => new ActorThreadQueueV2(64));
            Supervisor = new ActorSupervisor(container.Object, NullLogger<ActorSupervisor>.Instance);
            var id = new ActorMailboxId(ActorType.Command, "RestartSafety");
            Actor = new RecordingActor(id, new ActorMailbox(Supervisor, id), delay);
            ThreadId = new(ActorType.Command, "RestartSafety", "entity-1");
            Supervisor.AddActor(Actor);
        }

        public ValueTask DisposeAsync() => Supervisor.DisposeAsync();
    }

    sealed class RecordingActor(ActorMailboxId id, IActorMailbox mailbox, TimeSpan delay) : IActor
    {
        readonly ConcurrentQueue<int> _processed = [];
        public ActorMailboxId Id { get; } = id;
        public IActorMailbox Mailbox { get; } = mailbox;
        public bool IsRunning => true;
        public IReadOnlyCollection<int> Processed => _processed;
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task? ProcessingGate { get; set; }
        public ValueTask StartAsync(IActorSupervisor supervisor) => ValueTask.CompletedTask;
        public ValueTask StopAsync() => ValueTask.CompletedTask;
        public ValueTask HandleMessageAsync(IActorMessage message) => HandleMessageAsync(message, message.Subject.ThreadId);
        public async ValueTask HandleMessageAsync(IActorMessage message, ActorThreadId threadId)
        {
            Started.TrySetResult();
            if (ProcessingGate is { } gate) await gate.ConfigureAwait(false);
            if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(false);
            _processed.Enqueue(((Message)message).Value);
            Completed.TrySetResult();
        }
    }

    sealed class Message(int value) : IActorMessage, IActorDeliveryCompletion
    {
        int _disposed;
        public int Value { get; } = value;
        public int DisposeCount => Volatile.Read(ref _disposed);
        public bool DeliverySucceeded { get; private set; }
        public int CompletionCount { get; private set; }
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ActorSubject Subject { get; } = new(ActorType.Command, "RestartSafety", "Run", "entity-1");
        public ActorSubject ReplySubject { get; set; }
        public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand => default;
        public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent => default;
        public TQuery? AsQuery<TQuery, TResult>() where TQuery : class, IQuery<TResult> where TResult : class => default;
        public ValueTask ReplyAsync<TResult>(TResult result) where TResult : class => ValueTask.CompletedTask;
        public void ReleasePayload() { }
        public NatsMsg<byte[]> GetMessage() => default;
        public void Dispose()
        {
            Interlocked.Increment(ref _disposed);
            Disposed.TrySetResult();
        }
        public ValueTask CompleteDeliveryAsync(bool succeeded)
        {
            CompletionCount++;
            DeliverySucceeded = succeeded;
            return ValueTask.CompletedTask;
        }
    }
}
