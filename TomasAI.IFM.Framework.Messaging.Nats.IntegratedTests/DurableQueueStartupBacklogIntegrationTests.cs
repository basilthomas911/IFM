using FluentAssertions;
using NATS.Net;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace TomasAI.IFM.Framework.Messaging.Nats.IntegratedTests;

[Trait("Category", "Integration")]
public sealed class DurableQueueStartupBacklogIntegrationTests
{
    [Fact]
    public async Task LargeReplayBacklogKeepsSharedConnectionResponsiveAndPreservesEveryMessage()
    {
        var url = Environment.GetEnvironmentVariable("IFM_NATS_URL") ?? "nats://localhost:4222";
        var id = "startup_backlog_" + Guid.NewGuid().ToString("N");
        var names = new NatsJSDurableQueueNames(id + "_PROCESS", id + ".process", "process",
            id + "_REPLAY", id + ".replay", "replay");
        await using var manager = new NatsConnectionManager();
        await using var transport = new NatsJSDurableQueueTransport(new NatsJetStreamConsumerOptions { Url = url }, manager);
        await using var admin = new NatsClient(url);
        var js = admin.CreateJetStreamContext();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        try
        {
            await transport.EnsureQueueAsync(id, new(names, TimeSpan.FromMinutes(2), 3, []), token);
            // 65 MiB exceeds the broker's default pending limit. Stop application
            // consumption after one delivery to exercise transport prefetch pressure.
            const int count = 520;
            var payload = new byte[128 * 1024];
            for (var i = 0; i < count; i++)
            {
                BitConverter.TryWriteBytes(payload.AsSpan(), i);
                await transport.PublishReplayAsync(id, payload, $"{id}-{i}", token);
            }
            await using var reader = transport.ConsumeReplayAsync(id, token).GetAsyncEnumerator(token);
            (await reader.MoveNextAsync()).Should().BeTrue();
            await Task.Delay(TimeSpan.FromSeconds(1), token);
            var consumer = await js.GetConsumerAsync(names.ReplayStream, names.ReplayConsumer, cancellationToken: token);
            consumer.Info.NumAckPending.Should().BeLessThan(100, "prefetch must be bounded by bytes as well as message count");
            (await manager.ProbeAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(2), token)).Should().NotBeNull();
            for (var i = 0; i < count; i++)
            {
                BitConverter.ToInt32(reader.Current.Data).Should().Be(i);
                reader.Current.DeliveryCount.Should().Be(1);
                await reader.Current.AckAsync(token);
                if (i + 1 < count) (await reader.MoveNextAsync()).Should().BeTrue();
            }
            await manager.ProbeAsync(token);
        }
        finally
        {
            await js.DeleteStreamAsync(names.ProcessStream);
            await js.DeleteStreamAsync(names.ReplayStream);
        }
    }
}
