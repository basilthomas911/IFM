using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NATS.Client.Core;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests.EventModelActor;

public sealed class ActorThreadPoolV2Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Causal_completion_follows_settlement_and_cleanup_and_reports_settlement_failure(bool failSettlement)
    {
        var scope = new RecordingCompletionScope();
        var runtime = CreateRuntime(1, messageOriginScope: scope);
        await using var pool = runtime.Pool;
        var message = new TestActorMessage(1) { Owner = runtime.Actor, FailSettlement = failSettlement };
        Assert.True(await runtime.Mailbox.ThreadQueues.WriteAsync(message));
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)));
        var observed = Assert.Single(scope.Completed);
        Assert.Equal(!failSettlement, observed.Success);
        Assert.Equal(1, observed.Disposals);
        Assert.Equal(new[] { true }, observed.DeliveryOutcomes);
    }

    sealed class RecordingCompletionScope : IActorMessageOriginScope, IActorMessageCompletionObserver
    {
        internal readonly ConcurrentQueue<(bool Success, int Disposals, bool[] DeliveryOutcomes)> Completed = new();
        public IDisposable? Enter(IActorMessage message) => null;
        public IDisposable? EnterBatch(IReadOnlyList<IActorMessage> messages) => null;
        public void CompleteProcessing(IActorMessage message, bool succeeded)
        {
            var test = (TestActorMessage)message;
            Completed.Enqueue((succeeded, test.DisposeCount, test.DeliveryOutcomes.ToArray()));
        }
    }

    [Fact]
    public async Task Optional_origin_scope_stays_on_the_real_handler_across_await_and_does_not_leak_to_the_next_message()
    {
        var scope = new RecordingOriginScope();
        var observed = new ConcurrentQueue<int?>();
        var runtime = CreateRuntime(2, handlerDelay: TimeSpan.FromMilliseconds(5), messageOriginScope: scope);
        runtime.Actor.ObserveProcessing = () => observed.Enqueue(scope.Current.Value);
        await using var pool = runtime.Pool;
        foreach (var sequence in new[] { 1, 2 })
            Assert.True(await runtime.Mailbox.ThreadQueues.WriteAsync(new TestActorMessage(sequence) { Owner = runtime.Actor }));
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)));
        Assert.Equal(new int?[] { 1, 1, 2, 2 }, observed);
        Assert.Equal(2, scope.Disposed); Assert.Null(scope.Current.Value);
    }

    sealed class RecordingOriginScope : IActorMessageOriginScope
    {
        internal readonly AsyncLocal<int?> Current = new();
        internal int Disposed;
        public IDisposable Enter(IActorMessage message)
        {
            var previous = Current.Value; Current.Value = ((TestActorMessage)message).Sequence;
            return new Scope(this, previous);
        }
        public IDisposable EnterBatch(IReadOnlyList<IActorMessage> messages) => throw new InvalidOperationException("Unexpected batch.");
        sealed class Scope(RecordingOriginScope owner, int? previous) : IDisposable
        { public void Dispose() { owner.Current.Value = previous; Interlocked.Increment(ref owner.Disposed); } }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sampled_query_success_has_one_entry_exit_pair_and_slow_override_restores_the_pair(bool slow)
    {
        var logger = new RecordingLogger();
        var policy = new ActorInformationLoggingOptions
        { SuccessfulQuerySampleEvery = 100, SlowOperationMilliseconds = slow ? 1 : null }.Compile();
        var runtime = CreateRuntime(2, handlerDelay: slow ? TimeSpan.FromMilliseconds(10) : default,
            logger: logger, informationLoggingPolicy: policy, actorType: ActorType.Query);
        await using var pool = runtime.Pool;
        for (var index = 1; index <= 2; index++)
            (await runtime.Mailbox.ThreadQueues.WriteAsync(new TestActorMessage(index, actorType: ActorType.Query) { Owner = runtime.Actor })).Should().BeTrue();
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5))).Should().BeTrue();
        logger.Events.Count(entry => entry.EventId == 7001).Should().Be(slow ? 2 : 1);
        logger.Events.Count(entry => entry.EventId == 7002).Should().Be(slow ? 2 : 1);
        policy.SampledOutCount.Should().Be(slow ? 0 : 1);
    }

    [Fact]
    public async Task Realtime_generation_is_checked_when_queued_message_reaches_actor_handler()
    {
        var current = Guid.NewGuid();
        var runtime = CreateRuntime(1, actorType: ActorType.Realtime,
            realtimeSourceAdmission: new TestRealtimeGuard(current));
        await using var pool = runtime.Pool;
        var old = new TestActorMessage(1, actorType: ActorType.Realtime)
        { Owner = runtime.Actor, SourceDataset = "GLBX.MDP3", SourceGenerationId = Guid.NewGuid() };
        var accepted = new TestActorMessage(2, actorType: ActorType.Realtime)
        { Owner = runtime.Actor, SourceDataset = "GLBX.MDP3", SourceGenerationId = current };

        (await runtime.Mailbox.ThreadQueues.WriteAsync(old)).Should().BeTrue();
        (await runtime.Mailbox.ThreadQueues.WriteAsync(accepted)).Should().BeTrue();
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)))
            .Should().BeTrue();

        runtime.Actor.Sequences.Should().Equal(2);
        old.DisposeCount.Should().Be(1);
        accepted.DisposeCount.Should().Be(1);
    }

    [Fact]
    public async Task Realtime_completion_evidence_counts_only_successful_expected_generation_and_route()
    {
        var current = Guid.NewGuid();
        var evidence = new RealtimeActorCompletionEvidence();
        evidence.Arm(new("GLBX.MDP3", current, ActorType.Realtime, "SchedulerTest", "Run"));
        var runtime = CreateRuntime(2, actorType: ActorType.Realtime,
            realtimeSourceAdmission: new TestRealtimeGuard(current),
            realtimeCompletionEvidence: evidence);
        await using var pool = runtime.Pool;
        var stale = new TestActorMessage(1, actorType: ActorType.Realtime)
        { Owner = runtime.Actor, SourceDataset = "GLBX.MDP3", SourceGenerationId = Guid.NewGuid() };
        var accepted = new TestActorMessage(2, actorType: ActorType.Realtime)
        { Owner = runtime.Actor, SourceDataset = "GLBX.MDP3", SourceGenerationId = current };
        var secondAccepted = new TestActorMessage(3, actorType: ActorType.Realtime)
        { Owner = runtime.Actor, SourceDataset = "GLBX.MDP3", SourceGenerationId = current };

        (await runtime.Mailbox.ThreadQueues.WriteAsync(stale)).Should().BeTrue();
        (await runtime.Mailbox.ThreadQueues.WriteAsync(accepted)).Should().BeTrue();
        (await runtime.Mailbox.ThreadQueues.WriteAsync(secondAccepted)).Should().BeTrue();
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5))).Should().BeTrue();

        evidence.Capture().Completed.Should().Be(2);
        evidence.Capture().LastCompletedUtc.Should().NotBeNull();
        evidence.Arm(new("GLBX.MDP3", current, ActorType.Realtime, "SchedulerTest", "Other"));
        evidence.Capture().Completed.Should().Be(0);
        evidence.Arm(new("GLBX.MDP3", Guid.NewGuid(), ActorType.Realtime, "SchedulerTest", "Run"));
        evidence.Capture().Completed.Should().Be(0);
        evidence.Disarm();
        evidence.Capture().Target.Should().BeNull();
    }

    [Fact]
    public async Task InformationPolicy_SuppressesConfiguredSuccessfulRouteOnly()
    {
        var logger = new RecordingLogger();
        var policy = new ActorInformationLoggingOptions
        {
            SuppressedRoutes =
            [
                new() { ActorType = ActorType.Command, Name = "SchedulerTest", Verb = "Run" }
            ]
        }.Compile();
        var runtime = CreateRuntime(1, logger: logger, informationLoggingPolicy: policy);
        await using var pool = runtime.Pool;

        (await runtime.Mailbox.ThreadQueues.WriteAsync(
            new TestActorMessage(1) { Owner = runtime.Actor })).Should().BeTrue();
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5))).Should().BeTrue();

        logger.Events.Where(entry => entry.EventId == 7001 || entry.EventId == 7002).Should().BeEmpty();
    }

    [Fact]
    public async Task LoggingElapsedTime_IsIndependentOfOptionalMetricTimer()
    {
        var logger = new RecordingLogger();
        var runtime = CreateRuntime(1, logger: logger);
        await using var pool = runtime.Pool;

        (await runtime.Mailbox.ThreadQueues.WriteAsync(
            new TestActorMessage(1) { Owner = runtime.Actor })).Should().BeTrue();
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5))).Should().BeTrue();

        var exit = logger.Events.Single(entry => entry.EventId == 7002);
        exit.ElapsedMilliseconds.Should().NotBeNull();
        exit.ElapsedMilliseconds!.Value.Should().BeGreaterThanOrEqualTo(0).And.BeLessThan(5_000);
    }

    [Fact]
    public async Task SameEntity_IsFifoNonConcurrent_AndDisposesEveryMessageOnce()
    {
        const int messageCount = 500;
        var runtime = CreateRuntime(messageCount);
        await using var pool = runtime.Pool;

        for (var sequence = 0; sequence < messageCount; sequence++)
            (await runtime.Mailbox.ThreadQueues.WriteAsync(
                new TestActorMessage(sequence) { Owner = runtime.Actor })).Should().BeTrue();

        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Actor.DisposedCompleted.WaitAsync(TimeSpan.FromSeconds(10));

        runtime.Actor.MaximumEntityConcurrency.Should().Be(1);
        runtime.Actor.Sequences.Should().Equal(Enumerable.Range(0, messageCount));
        runtime.Actor.DisposeCounts.Should().HaveCount(messageCount);
        runtime.Actor.DisposeCounts.Values.Should().OnlyContain(count => count == 1);
    }

    [Theory]
    [InlineData(ActorMailboxImplementation.MpscRing)]
    [InlineData(ActorMailboxImplementation.SpscRing)]
    public async Task RingMailbox_PlugsIntoActorPoolAndPreservesFifoSingleConsumerExecution(
        ActorMailboxImplementation mailboxImplementation)
    {
        const int messageCount = 500;
        var runtime = CreateRuntime(
            messageCount,
            mailboxImplementation: mailboxImplementation);
        await using var pool = runtime.Pool;

        for (var sequence = 0; sequence < messageCount; sequence++)
        {
            (await runtime.Mailbox.ThreadQueues.WriteAsync(
                new TestActorMessage(sequence) { Owner = runtime.Actor })).Should().BeTrue();
        }
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Actor.DisposedCompleted.WaitAsync(TimeSpan.FromSeconds(10));

        runtime.Actor.MaximumEntityConcurrency.Should().Be(1);
        runtime.Actor.Sequences.Should().Equal(Enumerable.Range(0, messageCount));
        runtime.Actor.DisposeCounts.Values.Should().OnlyContain(count => count == 1);
    }

    [Fact]
    public async Task DifferentEntities_CanRunConcurrently()
    {
        const int messageCount = 128;
        var runtime = CreateRuntime(messageCount, handlerDelay: TimeSpan.FromMilliseconds(2));
        await using var pool = runtime.Pool;

        var writes = Enumerable.Range(0, messageCount)
            .Select(sequence => runtime.Mailbox.ThreadQueues.WriteAsync(
                new TestActorMessage(sequence, $"entity-{sequence}") { Owner = runtime.Actor }).AsTask());

        (await Task.WhenAll(writes)).Should().OnlyContain(accepted => accepted);
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(10));

        runtime.Actor.MaximumGlobalConcurrency.Should().BeGreaterThan(1);
        runtime.Actor.MaximumEntityConcurrency.Should().Be(1);
    }

    [Fact]
    public async Task DisposeAsync_DrainsAcceptedMessagesBeforeWorkersStop()
    {
        const int messageCount = 300;
        var runtime = CreateRuntime(messageCount, handlerDelay: TimeSpan.FromMilliseconds(1));
        runtime.Pool.BeginDrainMeasurement();

        for (var sequence = 0; sequence < messageCount; sequence++)
        {
            (await runtime.Mailbox.ThreadQueues.WriteAsync(
                new TestActorMessage(sequence) { Owner = runtime.Actor })).Should().BeTrue();
        }

        await runtime.Pool.DisposeAsync();

        runtime.Actor.Sequences.Should().HaveCount(messageCount);
        runtime.Actor.DisposeCounts.Should().HaveCount(messageCount);
        runtime.Actor.DisposeCounts.Values.Should().OnlyContain(count => count == 1);
        runtime.Pool.DrainedMessageCount.Should().Be(messageCount);
    }

    [Fact]
    public async Task WaitForIdleAsync_WaitsForActiveMailboxAndQuietPeriod()
    {
        var runtime = CreateRuntime(expectedMessages: 1, handlerDelay: TimeSpan.FromMilliseconds(100));
        await using var pool = runtime.Pool;

        (await runtime.Mailbox.ThreadQueues.WriteAsync(
            new TestActorMessage(1) { Owner = runtime.Actor })).Should().BeTrue();

        var becameIdle = await pool.WaitForIdleAsync(
            TimeSpan.FromMilliseconds(25),
            TimeSpan.FromSeconds(2));

        becameIdle.Should().BeTrue();
        runtime.Actor.Sequences.Should().Equal(1);
    }

    [Fact]
    public async Task WaitForIdleAsync_ReturnsFalseAtHardTimeoutWhileMailboxIsActive()
    {
        var runtime = CreateRuntime(expectedMessages: 1, handlerDelay: TimeSpan.FromMilliseconds(250));
        await using var pool = runtime.Pool;

        (await runtime.Mailbox.ThreadQueues.WriteAsync(
            new TestActorMessage(1) { Owner = runtime.Actor })).Should().BeTrue();

        var becameIdle = await pool.WaitForIdleAsync(
            TimeSpan.FromMilliseconds(25),
            TimeSpan.FromMilliseconds(50));

        becameIdle.Should().BeFalse();
    }

    [Fact]
    public async Task ZeroRetainedIdleQueues_RetiresEntityQueueAfterDrain()
    {
        var runtime = CreateRuntime(expectedMessages: 1, maxRetainedIdleQueues: 0);
        await using var pool = runtime.Pool;

        (await runtime.Mailbox.ThreadQueues.WriteAsync(
            new TestActorMessage(1) { Owner = runtime.Actor })).Should().BeTrue();

        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(10));
        SpinWait.SpinUntil(
                () => runtime.Mailbox.ThreadQueues.Count == 0,
                TimeSpan.FromSeconds(2))
            .Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ConcurrentWritesWithIdleRetirement_ProcessAndDisposeEveryMessageOnce(int retentionLimit)
    {
        const int messageCount = 512;
        var runtime = CreateRuntime(messageCount, maxRetainedIdleQueues: retentionLimit);
        await using var pool = runtime.Pool;

        await Parallel.ForEachAsync(Enumerable.Range(0, messageCount), async (sequence, _) =>
        {
            var message = new TestActorMessage(sequence, $"entity-{sequence % 8}") { Owner = runtime.Actor };
            (await runtime.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();
        });
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Actor.DisposedCompleted.WaitAsync(TimeSpan.FromSeconds(10));

        runtime.Actor.Sequences.Should().BeEquivalentTo(Enumerable.Range(0, messageCount));
        runtime.Actor.DisposeCounts.Values.Should().OnlyContain(count => count == 1);
        runtime.Actor.MaximumEntityConcurrency.Should().Be(1);
        SpinWait.SpinUntil(() => runtime.Mailbox.ThreadQueues.Count <= retentionLimit,
            TimeSpan.FromSeconds(2)).Should().BeTrue();
    }

    [Fact]
    public async Task EnforcedFullMailbox_RejectsSynchronously_AndStopReleasesAcceptedCharge()
    {
        var options = CreateEnforcedOptions(globalMessages: 4, mailboxMessages: 1);
        var controller = new ActorAdmissionController(options);
        var mailboxId = new ActorMailboxId(ActorType.Command, "AdmissionQueueTest");
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => new ActorThreadQueueV2(controller, capacity: 1));
        var thread = new Mock<IActorThread>();
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        supervisor.Setup(instance => instance.GetThreadAsync(It.IsAny<ActorThreadId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(thread.Object);
        var mailbox = new ActorMailbox(supervisor.Object, mailboxId, 1, controller);
        var first = new TestActorMessage(1);
        var rejectedMessage = new TestActorMessage(2);

        (await mailbox.ThreadQueues.TryAdmitAsync(first, first.Subject)).Accepted.Should().BeTrue();
        var pending = mailbox.ThreadQueues.TryAdmitAsync(rejectedMessage, rejectedMessage.Subject);

        pending.IsCompletedSuccessfully.Should().BeTrue();
        pending.Result.Reason.Should().Be(ActorAdmissionReason.MailboxLimit);
        controller.CurrentMessageCount.Should().Be(1);
        controller.CurrentByteCount.Should().Be(10);
        rejectedMessage.DisposeCount.Should().Be(0, "rejected payload ownership remains with the caller");

        mailbox.ThreadQueues.TryGetThreadQueue(first.Subject.ThreadId, out var queue).Should().BeTrue();
        queue!.Stop();
        controller.CurrentMessageCount.Should().Be(0);
        controller.CurrentByteCount.Should().Be(0);
        first.DisposeCount.Should().Be(1);
        rejectedMessage.Dispose();
    }

    [Fact]
    public async Task ConcurrentColdQueueCreation_KeepsOneQueue_AndStopsEveryLoser()
    {
        const int producerCount = 8;
        using var creationBarrier = new Barrier(producerCount);
        var created = new ConcurrentBag<TrackingQueue>();
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>()).Returns(() =>
        {
            var queue = new TrackingQueue();
            created.Add(queue);
            creationBarrier.SignalAndWait(TimeSpan.FromSeconds(5));
            return queue;
        });
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        var queues = new ActorThreadQueues(supervisor.Object, maxRetainedIdleQueues: 1);
        var threadId = new ActorThreadId(ActorType.Command, "ColdQueue", "1");

        var resolved = await Task.WhenAll(Enumerable.Range(0, producerCount)
            .Select(_ => Task.Run(() => queues.GetThreadQueue(threadId))));

        resolved.Distinct(ReferenceEqualityComparer.Instance).Should().ContainSingle();
        queues.Count.Should().Be(1);
        created.Should().HaveCount(producerCount);
        created.Sum(queue => queue.StopCount).Should().Be(producerCount - 1);
        created.Sum(queue => queue.StartCount).Should().Be(producerCount);
        queues.ReleaseThreadQueue(threadId);
        queues.Count.Should().Be(1, "failed concurrent publications must not inflate retention accounting");
        resolved[0].Stop();
    }

    [Fact]
    public async Task EnforcedHighCardinalityBurst_CreatesNoMoreQueuesThanGlobalCapacity()
    {
        const int globalLimit = 16;
        var options = CreateEnforcedOptions(globalLimit, mailboxMessages: 1);
        var controller = new ActorAdmissionController(options);
        var mailboxId = new ActorMailboxId(ActorType.Command, "CardinalityTest");
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => new ActorThreadQueueV2(controller, capacity: 1));
        var thread = new Mock<IActorThread>();
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        supervisor.Setup(instance => instance.GetThreadAsync(It.IsAny<ActorThreadId>(), It.IsAny<CancellationToken>()))
            .Returns((ActorThreadId _, CancellationToken _) => ValueTask.FromResult(thread.Object));
        var mailbox = new ActorMailbox(supervisor.Object, mailboxId, globalLimit, controller);

        var results = await Task.WhenAll(Enumerable.Range(0, 128).Select(index =>
        {
            var message = new TestActorMessage(index, $"entity-{index}");
            return mailbox.ThreadQueues.TryAdmitAsync(message, message.Subject).AsTask();
        }));

        results.Count(result => result.Accepted).Should().Be(globalLimit);
        results.Where(result => !result.Accepted).Should()
            .OnlyContain(result => result.Reason == ActorAdmissionReason.GlobalMessageLimit);
        mailbox.ThreadQueues.Count.Should().Be(globalLimit);
        controller.CurrentMessageCount.Should().Be(globalLimit);

        foreach (var index in Enumerable.Range(0, globalLimit))
        {
            var threadId = new ActorThreadId(ActorType.Command, "SchedulerTest", $"entity-{index}");
            mailbox.ThreadQueues.TryGetThreadQueue(threadId, out var queue).Should().BeTrue();
            queue!.Stop();
        }
        controller.CurrentMessageCount.Should().Be(0);
        controller.CurrentByteCount.Should().Be(0);
    }

    [Fact]
    public void RetiredQueueRetry_ReusesOneReservation_AndStoppingReturnsDistinctReason()
    {
        var controller = new ActorAdmissionController(CreateEnforcedOptions(2, mailboxMessages: 1));
        var message = new TestActorMessage(1);
        controller.TryReserve(message, ActorType.Command, out var charge).Accepted.Should().BeTrue();
        using var retired = new ActorThreadQueueV2(controller, capacity: 1);
        retired.SetId(message.Subject.ThreadId);
        retired.Start();
        var retiredQueue = (IScheduledActorThreadQueue)retired;
        retiredQueue.TryRetire().Should().BeTrue();

        var retry = retiredQueue.TryWriteReserved(message, charge, default);

        retry.Reason.Should().Be(ActorAdmissionReason.MailboxRetired);
        controller.CurrentMessageCount.Should().Be(1);
        using var replacement = new ActorThreadQueueV2(controller, capacity: 1);
        replacement.SetId(message.Subject.ThreadId);
        replacement.Start();
        var replacementQueue = (IScheduledActorThreadQueue)replacement;
        replacementQueue.TryWriteReserved(message, charge, default).Accepted.Should().BeTrue();
        replacementQueue.TryRead(out var dequeued).Should().BeTrue();
        dequeued!.Dispose();
        controller.CurrentMessageCount.Should().Be(0);

        replacement.Stop();
        var stoppingMessage = new TestActorMessage(2);
        controller.TryReserve(stoppingMessage, ActorType.Command, out var stoppingCharge).Accepted.Should().BeTrue();
        replacementQueue.TryWriteReserved(stoppingMessage, stoppingCharge, default).Reason
            .Should().Be(ActorAdmissionReason.Stopping);
        controller.Release(stoppingCharge);
        stoppingMessage.Dispose();
        controller.CurrentMessageCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false, "missing")]
    [InlineData(true, "missing")]
    [InlineData(false, "uninitialized")]
    [InlineData(true, "uninitialized")]
    [InlineData(false, "disposed")]
    [InlineData(true, "disposed")]
    [InlineData(false, "canceled")]
    [InlineData(true, "canceled")]
    public async Task DirectAdmission_ValidatesLifecycleAndReturnsReservation(bool asynchronous, string state)
    {
        var controller = new ActorAdmissionController(new() { Mode = ActorAdmissionMode.ObserveOnly });
        var supervisor = new Mock<IActorSupervisor>();
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => new ActorThreadQueueV2(controller, 4));
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        var children = new ConcurrentDictionary<ActorMailboxId, IActor>();
        supervisor.SetupGet(instance => instance.Children).Returns(children);
        await using var pool = new ActorThreadPoolV2(supervisor.Object, NullLogger.Instance);
        supervisor.SetupGet(instance => instance.ThreadPool).Returns(pool);
        if (state != "uninitialized") pool.Initialize(2);
        var message = new TestActorMessage(1);
        var mailbox = new ActorMailbox(supervisor.Object, message.Subject.ThreadId.MailboxId, 4, controller);
        var actor = new RecordingActor(message.Subject.ThreadId.MailboxId, mailbox, 1, default);
        children[actor.Id] = actor;
        if (state == "missing") children.TryRemove(actor.Id, out _);
        if (state == "disposed") await pool.DisposeAsync();
        using var cancellation = new CancellationTokenSource();
        if (state == "canceled") cancellation.Cancel();
        Func<Task> admit = async () =>
        {
            if (asynchronous)
                await mailbox.ThreadQueues.TryAdmitAsync(message, message.Subject, cancellation.Token);
            else
                mailbox.ThreadQueues.TryAdmit(message, message.Subject, cancellation.Token);
        };
        switch (state)
        {
            case "missing": await admit.Should().ThrowAsync<KeyNotFoundException>(); break;
            case "uninitialized": await admit.Should().ThrowAsync<InvalidOperationException>(); break;
            case "disposed": await admit.Should().ThrowAsync<ObjectDisposedException>(); break;
            case "canceled": await admit.Should().ThrowAsync<OperationCanceledException>(); break;
        }
        controller.CurrentMessageCount.Should().Be(0);
        controller.CurrentByteCount.Should().Be(0);
        message.DisposeCount.Should().Be(0, "failed admission leaves payload ownership with its caller");
        supervisor.Verify(instance => instance.GetThread(It.IsAny<ActorThreadId>()), Times.Never);
        supervisor.Verify(instance => instance.GetThreadAsync(It.IsAny<ActorThreadId>(), It.IsAny<CancellationToken>()), Times.Never);
        message.Dispose();
    }

    [Fact]
    public async Task SignalAlreadyInFlight_RemainsSafeAfterWorkerArrayIsDisposed()
    {
        var runtime = CreateRuntime(0);
        var id = new ActorThreadId(ActorType.Command, "SchedulerTest", "same");
        runtime.Pool.ValidateAdmission(id, default);
        await runtime.Pool.DisposeAsync();
        runtime.Pool.Count.Should().Be(0);
        // Reproduce disposal between admission validation and notification.
        runtime.Pool.SignalMailbox(id);
    }

    [Fact]
    public async Task SynchronousDirectAdmission_WakesIdleMailboxRepeatedly()
    {
        var runtime = CreateRuntime(20);
        await using var pool = runtime.Pool;
        for (var index = 0; index < 20; index++)
        {
            var message = new TestActorMessage(index) { Owner = runtime.Actor };
            runtime.Mailbox.ThreadQueues.Write(message, message.Subject)
                .Should().BeTrue();
            (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)))
                .Should().BeTrue();
        }
        await runtime.Actor.DisposedCompleted.WaitAsync(TimeSpan.FromSeconds(5));
        runtime.Actor.Sequences.Should().Equal(Enumerable.Range(0, 20));
        runtime.Actor.MaximumEntityConcurrency.Should().Be(1);
    }

    [Fact]
    public async Task ActorOwnedMetrics_ReportSuccessfulMailboxProcessing()
    {
        var runtime = CreateRuntime(1);
        await using var pool = runtime.Pool;
        var message = new TestActorMessage(17) { Owner = runtime.Actor };

        (await runtime.Mailbox.ThreadQueues.WriteAsync(message)).Should().BeTrue();
        await runtime.Actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)))
            .Should().BeTrue();

        var snapshot = runtime.Mailbox.Metrics.CaptureSnapshot();
        snapshot.ActorId.Should().Be(runtime.Actor.Id);
        snapshot.Mailboxes.Should().ContainSingle();
        var entity = snapshot.Mailboxes.Single();
        entity.ThreadId.Should().Be(message.Subject.ThreadId);
        entity.Accepted.Should().Be(1);
        entity.Dequeued.Should().Be(1);
        entity.Succeeded.Should().Be(1);
        entity.HandledFailures.Should().Be(0);
        entity.EscapedFailures.Should().Be(0);
        entity.IsProcessing.Should().BeFalse();
        entity.QueueDepth.Should().Be(0);
        message.DeliveryOutcomes.Should().Equal(true);
    }

    [Fact]
    public async Task EscapedMessageFailure_IsContained_AndNextMessageOnMailboxRuns()
    {
        var mailboxId = new ActorMailboxId(ActorType.Command, "SchedulerTest");
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => new ActorThreadQueueV2(64));
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        var pool = new ActorThreadPoolV2(supervisor.Object, NullLogger.Instance);
        await using var poolLifetime = pool;
        pool.Initialize(2);
        supervisor.SetupGet(instance => instance.ThreadPool).Returns(pool);
        var mailbox = new ActorMailbox(supervisor.Object, mailboxId);
        var actor = new FailOnceActor(mailboxId, mailbox);
        supervisor.SetupGet(instance => instance.Children)
            .Returns(new Dictionary<ActorMailboxId, IActor> { [mailboxId] = actor });

        var first = new TestActorMessage(1, "same");
        var second = new TestActorMessage(2, "same");
        (await mailbox.ThreadQueues.WriteAsync(first)).Should().BeTrue();
        (await mailbox.ThreadQueues.WriteAsync(second)).Should().BeTrue();
        await actor.Completed.WaitAsync(TimeSpan.FromSeconds(5));
        (await pool.WaitForIdleAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)))
            .Should().BeTrue();

        var entity = mailbox.Metrics.CaptureSnapshot().Mailboxes.Single();
        entity.Accepted.Should().Be(2);
        entity.Dequeued.Should().Be(2);
        entity.Succeeded.Should().Be(1);
        entity.EscapedFailures.Should().Be(1);
        entity.LastExceptionType.Should().Contain(nameof(InvalidOperationException));
        entity.LastError.Should().Be("injected actor failure");
        actor.Processed.Should().Equal(1, 2);
        first.DeliveryOutcomes.Should().Equal(false);
        second.DeliveryOutcomes.Should().Equal(true);
    }

    [Fact]
    public async Task EntityMailbox_CanPauseDrainRetireAndResumeAtNextGeneration()
    {
        var mailboxId = new ActorMailboxId(ActorType.Command, "SchedulerTest");
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => new ActorThreadQueueV2(8));
        var thread = new Mock<IActorThread>();
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        supervisor.Setup(instance => instance.GetThread(It.IsAny<ActorThreadId>())).Returns(thread.Object);
        var mailbox = new ActorMailbox(supervisor.Object, mailboxId);
        var message = new TestActorMessage(1, "entity-restart");
        var id = message.Subject.ThreadId;

        mailbox.ThreadQueues.PauseAdmission(id);
        mailbox.ThreadQueues.TryAdmit(message, message.Subject).Reason
            .Should().Be(ActorAdmissionReason.Stopping);
        mailbox.ThreadQueues.ResumeAdmission(id);
        mailbox.ThreadQueues.TryAdmit(message, message.Subject).Accepted.Should().BeTrue();
        mailbox.ThreadQueues.TryGetThreadQueue(id, out var queue).Should().BeTrue();
        var scheduled = (IScheduledActorThreadQueue)queue!;
        scheduled.TryRead(out var accepted).Should().BeTrue();
        accepted!.Dispose();
        scheduled.CompleteDrain().Should().BeFalse();

        mailbox.ThreadQueues.PauseAdmission(id);
        (await mailbox.ThreadQueues.WaitForIdleAsync(id, TimeSpan.FromSeconds(1))).Should().BeTrue();
        mailbox.ThreadQueues.Retire(id).Should().BeTrue();
        mailbox.ThreadQueues.ResumeAdmission(id);
        mailbox.ThreadQueues.GetThreadQueue(id);

        var snapshot = mailbox.Metrics.CaptureSnapshot().Mailboxes.Single();
        snapshot.Generation.Should().Be(2);
        snapshot.IsAdmissionOpen.Should().BeTrue();
        snapshot.LifecycleState.Should().Be(ActorMailboxLifecycleState.Running);
    }

    [Fact]
    public async Task EntityMailbox_DrainTimeoutLeavesAdmissionClosedAndQuarantinesMailbox()
    {
        var mailboxId = new ActorMailboxId(ActorType.Command, "SchedulerTest");
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => new ActorThreadQueueV2(8));
        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);
        supervisor.Setup(instance => instance.GetThread(It.IsAny<ActorThreadId>()))
            .Returns(Mock.Of<IActorThread>());
        var mailbox = new ActorMailbox(supervisor.Object, mailboxId);
        var message = new TestActorMessage(1, "entity-timeout");
        var id = message.Subject.ThreadId;
        mailbox.ThreadQueues.TryAdmit(message, message.Subject).Accepted.Should().BeTrue();

        mailbox.ThreadQueues.PauseAdmission(id);
        (await mailbox.ThreadQueues.WaitForIdleAsync(id, TimeSpan.FromMilliseconds(10))).Should().BeFalse();

        var snapshot = mailbox.Metrics.CaptureSnapshot().Mailboxes.Single();
        snapshot.IsAdmissionOpen.Should().BeFalse();
        snapshot.LifecycleState.Should().Be(ActorMailboxLifecycleState.Quarantined);
        var rejected = new TestActorMessage(2, "entity-timeout");
        mailbox.ThreadQueues.TryAdmit(rejected, rejected.Subject).Accepted.Should().BeFalse();
        mailbox.ThreadQueues.TryGetThreadQueue(id, out var queue).Should().BeTrue();
        ((IScheduledActorThreadQueue)queue!).TryRead(out var queued).Should().BeTrue();
        queued!.Dispose();
        ((IScheduledActorThreadQueue)queue).CompleteDrain();
        rejected.Dispose();
    }

    static TestRuntime CreateRuntime(
        int expectedMessages,
        TimeSpan handlerDelay = default,
        int maxRetainedIdleQueues = ActorAdmissionOptions.ExistingRetainedIdleMailboxesPerActor,
        ActorMailboxImplementation mailboxImplementation = ActorMailboxImplementation.Channel,
        ILogger? logger = null,
        ActorInformationLoggingPolicy? informationLoggingPolicy = null,
        ActorType actorType = ActorType.Command,
        IRealtimeSourceAdmission? realtimeSourceAdmission = null,
        RealtimeActorCompletionEvidence? realtimeCompletionEvidence = null,
        IActorMessageOriginScope? messageOriginScope = null)
    {
        var mailboxId = new ActorMailboxId(actorType, "SchedulerTest");
        var container = new Mock<IContainerInstance>();
        container.Setup(instance => instance.Resolve<IActorThreadQueue>())
            .Returns(() => mailboxImplementation switch
            {
                ActorMailboxImplementation.Channel => new ActorThreadQueueV2(64),
                ActorMailboxImplementation.MpscRing => new ActorThreadQueueMpscRing(64),
                ActorMailboxImplementation.SpscRing => new ActorThreadQueueSpscRing(64),
                _ => throw new ArgumentOutOfRangeException(nameof(mailboxImplementation))
            });

        var supervisor = new Mock<IActorSupervisor>();
        supervisor.SetupGet(instance => instance.Container).Returns(container.Object);

        var pool = new ActorThreadPoolV2(
            supervisor.Object,
            logger ?? NullLogger.Instance,
            informationLoggingPolicy,
            realtimeSourceAdmission,
            realtimeCompletionEvidence, messageOriginScope);
        pool.Initialize(4);
        supervisor.SetupGet(instance => instance.ThreadPool).Returns(pool);
        supervisor.Setup(instance => instance.GetThread(It.IsAny<ActorThreadId>()))
            .Returns((ActorThreadId id) => pool.GetThread(id));
        supervisor.Setup(instance => instance.GetThreadAsync(It.IsAny<ActorThreadId>(), It.IsAny<CancellationToken>()))
            .Returns((ActorThreadId id, CancellationToken token) => pool.GetThreadAsync(id, token));

        var mailbox = new ActorMailbox(supervisor.Object, mailboxId, maxRetainedIdleQueues);
        var actor = new RecordingActor(mailboxId, mailbox, expectedMessages, handlerDelay);
        IReadOnlyDictionary<ActorMailboxId, IActor> children =
            new Dictionary<ActorMailboxId, IActor> { [mailboxId] = actor };
        supervisor.SetupGet(instance => instance.Children).Returns(children);

        return new TestRuntime(pool, mailbox, actor);
    }

    static ActorAdmissionOptions CreateEnforcedOptions(int globalMessages, int mailboxMessages)
        => new()
        {
            Mode = ActorAdmissionMode.Enforce,
            GlobalMessageLimit = globalMessages,
            GlobalByteLimit = globalMessages * 10,
            MaximumPayloadBytes = 10,
            DefaultActorTypeMessageLimit = globalMessages,
            DefaultActorTypeByteLimit = globalMessages * 10,
            DefaultMailboxMessageLimit = mailboxMessages
        };

    sealed record TestRuntime(
        ActorThreadPoolV2 Pool,
        ActorMailbox Mailbox,
        RecordingActor Actor);

    sealed class RecordingLogger : ILogger
    {
        readonly ConcurrentQueue<LogEntry> _events = new();
        public IReadOnlyCollection<LogEntry> Events => _events.ToArray();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            double? elapsed = null;
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                var elapsedValue = values.FirstOrDefault(value => value.Key == "ElapsedMilliseconds").Value;
                if (elapsedValue is double milliseconds)
                    elapsed = milliseconds;
            }
            _events.Enqueue(new(eventId.Id, elapsed));
        }
    }

    sealed record LogEntry(int EventId, double? ElapsedMilliseconds);

    sealed class FailOnceActor(ActorMailboxId id, IActorMailbox mailbox) : IActor
    {
        readonly ConcurrentQueue<int> _processed = new();
        readonly TaskCompletionSource _completed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ActorMailboxId Id { get; } = id;
        public IActorMailbox Mailbox { get; } = mailbox;
        public bool IsRunning => true;
        public Task Completed => _completed.Task;
        public IEnumerable<int> Processed => _processed;

        public ValueTask StartAsync(IActorSupervisor supervisor) => ValueTask.CompletedTask;
        public ValueTask StopAsync() => ValueTask.CompletedTask;

        public ValueTask HandleMessageAsync(IActorMessage message)
            => HandleMessageAsync(message, message.Subject.ThreadId);

        public ValueTask HandleMessageAsync(IActorMessage message, ActorThreadId threadId)
        {
            var value = ((TestActorMessage)message).Sequence;
            _processed.Enqueue(value);
            if (value == 2)
                _completed.TrySetResult();
            if (value == 1)
                throw new InvalidOperationException("injected actor failure");
            return ValueTask.CompletedTask;
        }
    }

    sealed class RecordingActor(
        ActorMailboxId id,
        IActorMailbox mailbox,
        int expectedMessages,
        TimeSpan handlerDelay) : IActor
    {
        readonly ConcurrentDictionary<ActorThreadId, int> _entityConcurrency = new();
        readonly ConcurrentQueue<int> _sequences = new();
        readonly ConcurrentDictionary<int, int> _disposeCounts = new();
        readonly TaskCompletionSource _completed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource _disposedCompleted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        int _processed;
        int _disposed;
        int _globalConcurrency;
        int _maximumGlobalConcurrency;
        int _maximumEntityConcurrency;

        public ActorMailboxId Id { get; } = id;
        public IActorMailbox Mailbox { get; } = mailbox;
        public bool IsRunning => true;
        public Task Completed => _completed.Task;
        public Task DisposedCompleted => _disposedCompleted.Task;
        public IEnumerable<int> Sequences => _sequences;
        public IReadOnlyDictionary<int, int> DisposeCounts => _disposeCounts;
        public int MaximumGlobalConcurrency => Volatile.Read(ref _maximumGlobalConcurrency);
        public int MaximumEntityConcurrency => Volatile.Read(ref _maximumEntityConcurrency);
        internal Action? ObserveProcessing;

        public ValueTask HandleMessageAsync(IActorMessage message)
            => HandleMessageAsync(message, message.Subject.ThreadId);

        public async ValueTask HandleMessageAsync(IActorMessage message, ActorThreadId threadId)
        {
            var entityConcurrency = _entityConcurrency.AddOrUpdate(threadId, 1, static (_, current) => current + 1);
            var globalConcurrency = Interlocked.Increment(ref _globalConcurrency);
            UpdateMaximum(ref _maximumEntityConcurrency, entityConcurrency);
            UpdateMaximum(ref _maximumGlobalConcurrency, globalConcurrency);
            try
            {
                ObserveProcessing?.Invoke();
                if (handlerDelay > TimeSpan.Zero)
                    await Task.Delay(handlerDelay).ConfigureAwait(false);
                ObserveProcessing?.Invoke();
                _sequences.Enqueue(((TestActorMessage)message).Sequence);
            }
            finally
            {
                _entityConcurrency.AddOrUpdate(threadId, 0, static (_, current) => current - 1);
                Interlocked.Decrement(ref _globalConcurrency);
                if (Interlocked.Increment(ref _processed) == expectedMessages)
                    _completed.TrySetResult();
            }
        }

        public ValueTask StartAsync(IActorSupervisor supervisor) => ValueTask.CompletedTask;
        public ValueTask StopAsync() => ValueTask.CompletedTask;

        public void RecordDispose(int sequence)
        {
            _disposeCounts.AddOrUpdate(sequence, 1, static (_, current) => current + 1);
            if (Interlocked.Increment(ref _disposed) == expectedMessages)
                _disposedCompleted.TrySetResult();
        }

        static void UpdateMaximum(ref int target, int value)
        {
            var current = Volatile.Read(ref target);
            while (value > current)
            {
                var observed = Interlocked.CompareExchange(ref target, value, current);
                if (observed == current)
                    return;
                current = observed;
            }
        }
    }

    sealed class TestActorMessage(int sequence, string entityId = "same",
        ActorType actorType = ActorType.Command) : IActorMessage, IActorDeliveryCompletion
    {
        readonly ConcurrentQueue<bool> _deliveryOutcomes = new();
        int _disposed;
        public int Sequence { get; } = sequence;
        public IEnumerable<bool> DeliveryOutcomes => _deliveryOutcomes;
        public int AdmissionSizeBytes => 10;
        public int DisposeCount => Volatile.Read(ref _disposed);
        public RecordingActor? Owner { get; init; }
        public bool FailSettlement { get; init; }
        public ActorSubject Subject { get; } = new(actorType, "SchedulerTest", "Run", entityId);
        public string? SourceDataset { get; init; }
        public Guid SourceGenerationId { get; init; }
        public ActorSubject ReplySubject { get; set; }
        public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand => default;
        public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent => default;
        public TQuery? AsQuery<TQuery, TResult>() where TQuery : class, IQuery<TResult> where TResult : class => default;
        public ValueTask ReplyAsync<TResult>(TResult result) where TResult : class => ValueTask.CompletedTask;
        public void ReleasePayload() { }
        public NatsMsg<byte[]> GetMessage() => default;
        public void Dispose()
        {
            if (Interlocked.Increment(ref _disposed) == 1)
                Owner?.RecordDispose(Sequence);
        }

        public ValueTask CompleteDeliveryAsync(bool succeeded)
        {
            _deliveryOutcomes.Enqueue(succeeded);
            if (FailSettlement) throw new InvalidOperationException("Injected transport acknowledgement failure.");
            return ValueTask.CompletedTask;
        }
    }

    sealed class TestRealtimeGuard(Guid acceptedGeneration) : IRealtimeSourceAdmission
    {
        public bool TryEnter(ActorSubject sourceSubject, string? dataset,
            Guid generationId, out IDisposable? processingLease)
        {
            processingLease = null;
            return dataset == "GLBX.MDP3" && generationId == acceptedGeneration;
        }
    }

    sealed class TrackingQueue : IActorThreadQueue
    {
        int _startCount;
        int _stopCount;
        public int StartCount => Volatile.Read(ref _startCount);
        public int StopCount => Volatile.Read(ref _stopCount);
        public ActorThreadId Id { get; private set; }
        public int Count => 0;
        public int Capacity => 1;
        public IActorThreadQueue SetId(ActorThreadId id)
        {
            Id = id;
            return this;
        }
        public IAsyncEnumerable<IActorMessage> ReadAllAsync(CancellationToken cancellationToken = default)
            => EmptyAsync();
        public IEnumerable<IActorMessage> ReadAll(CancellationToken cancellationToken = default) => [];
        public bool Write(IActorMessage message, CancellationToken cancellationToken = default) => false;
        public ValueTask EnqueueAsync(IActorMessage message, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
        public void Start() => Interlocked.Increment(ref _startCount);
        public void Stop() => Interlocked.Increment(ref _stopCount);

        static async IAsyncEnumerable<IActorMessage> EmptyAsync()
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
