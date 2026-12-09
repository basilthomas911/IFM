using NATS.Net;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.EventProjector;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

// Real PostgreSQL/JetStream execution of the shared durable engine with each newly required owner name.
// Actual domain contracts/descriptors are independently covered by RequiredProjectionDurableAdmissionTests.
// Probe events deliberately do not claim four business-owner end-to-end qualification.
public sealed partial class MarkerProjectorPipelineTests
{
    static readonly string[] RequiredOwners =
    [
        "BrokerAccountEventProjector", "DownloadLogEventProjector",
        "FuturesContractEventProjector", "FuturesItiSignalEventProjector", "StrategyExecutionHandoffEventProjector"
    ];

    public static TheoryData<string, bool> RequiredOwnerCases => new()
    {
        { "BrokerAccountEventProjector", false }, { "BrokerAccountEventProjector", true },
        { "DownloadLogEventProjector", false }, { "DownloadLogEventProjector", true },
        { "FuturesContractEventProjector", false }, { "FuturesContractEventProjector", true },
        { "FuturesItiSignalEventProjector", false }, { "FuturesItiSignalEventProjector", true }
        ,{ "StrategyExecutionHandoffEventProjector", false }, { "StrategyExecutionHandoffEventProjector", true }
    };

    [Theory]
    [MemberData(nameof(RequiredOwnerCases))]
    public async Task Required_owner_failure_after_commit_recovers_terminal_disposition_without_duplicate_target(
        string owner, bool batched)
    {
        var stream = await Append(batched, owner, 2);
        var first = new ProbeProjector(fixture, owner, false, true, null, null,
            durableAllowlist: RequiredOwners);
        await Assert.ThrowsAsync<InjectedFailure>(() => first.ProcessDomainEventAsync(stream.Events[0]).AsTask());
        var state = await fixture.Storage.ActorEventDb.GetEventProjectorExecutionStateAsync(
            new(stream.Events[0].EventId, owner));
        Assert.Equal(EventProjectorOutcomeType.Retrying, state!.Outcome);
        Assert.Null(state.ExecutionToken);
        Assert.Null(await fixture.Storage.ActorEventDb.GetEventProjectorStreamCheckpointAsync(owner, stream.Id));
        await Task.Delay(20); // Explicit 1ms fixture retry, never the production interval.
        var resumed = new ProbeProjector(fixture, owner, false, false, null, null,
            durableAllowlist: RequiredOwners);
        await Recover(resumed);
        await VerifyCompleted(stream, 2);
        Assert.Equal(1, resumed.AlreadyApplied);
        // A stale earlier source and fresh process instance cannot rewrite the later target/checkpoint.
        var restarted = new ProbeProjector(fixture, owner, false, false, null, null,
            durableAllowlist: RequiredOwners);
        await restarted.ProcessDomainEventAsync(stream.Events[0]);
        Assert.Equal(0, (await Recover(restarted)).Discovered);
        await VerifyCompleted(stream, 2);
    }

    [Theory]
    [MemberData(nameof(RequiredOwnerCases))]
    public async Task Required_owner_server_owned_duplicate_and_restart_settle_without_losing_source_identity(
        string owner, bool batched)
    {
        var stream = await Append(batched, owner, 1);
        var endpoint = Environment.GetEnvironmentVariable("IFM_MARKER_TEST_NATS_URL")
            ?? throw new InvalidOperationException("Isolated NATS fixture unavailable.");
        var options = new NatsJetStreamConsumerOptions { Url = endpoint };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var interval = TimeSpan.FromMilliseconds(100);
        await using (var producer = new NatsJSDurableReplayQueue(options))
        {
            await producer.PrepareAsync(owner, interval, deadline.Token);
            await producer.EnqueueAsync(owner, stream.Events[0], deadline.Token);
            await producer.EnqueueAsync(owner, stream.Events[0], deadline.Token);
        }
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        await using var consumer = new NatsJSDurableReplayQueue(options);
        await consumer.DequeueAsync(owner, async source =>
        {
            try
            {
                var message = Assert.IsType<ProbeEvent>(source);
                Assert.Equal(stream.Events[0].Id, message.Id);
                Assert.Equal(stream.Events[0].EventId, message.EventId);
                var projector = new ProbeProjector(fixture, owner, false, false, null, null,
                    durableAllowlist: RequiredOwners);
                await projector.ProcessDomainEventAsync(message);
                if (Interlocked.Increment(ref attempts) == 1) throw new InjectedFailure();
                completed.TrySetResult();
                return EventProjectorDeliveryResult.Completed;
            }
            catch (InjectedFailure) { throw; }
            catch (Exception error) { completed.TrySetException(error); throw; }
        }, deadline.Token);
        try
        {
            await consumer.StartAsync(owner, interval, deadline.Token);
            await completed.Task.WaitAsync(deadline.Token);
            await using var admin = new NatsClient(endpoint);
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
            await VerifyCompleted(stream, 1);
        }
        finally { await consumer.StopAsync(owner); }
    }
}
