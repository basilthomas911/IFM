using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed partial class EsDailyNativeInputQueueTests : IAsyncLifetime
{
    readonly string directory = Path.Combine(Path.GetTempPath(), "ifm-esdaily-input-" + Guid.NewGuid().ToString("N"));
    static readonly Guid Epoch = Guid.Parse("9fa4f3af-0e1d-4b39-bf87-1c66a2428bfc");
    static GenerateFuturesItiSignalCommand Source(long ordinal)
    {
        var at = new DateTime(2026, 12, 7, 14, 30, 0, DateTimeKind.Utc);
        var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 123, Epoch, ordinal, ordinal, at, at);
        return new("ES20261218", new(2026, 12, 7), TimeFrameType.Daily, at, 6000.25, 0)
        {
            InputsFrozen = true, SourceCursor = cursor,
            CommandId = EsDailyNativeCommandFactory.SourceIdentity("ES20261218", new(2026, 12, 7), cursor)
        };
    }
    public Task InitializeAsync() => Task.CompletedTask;
    public Task DisposeAsync() { if (Directory.Exists(directory)) Directory.Delete(directory, true); return Task.CompletedTask; }

    [Fact]
    public async Task Construction_has_no_IO_and_original_batch_survives_lost_reply_restart_and_acknowledgement()
    {
        var first = Source(1); var second = Source(2);
        await using (var queue = new EsDailyNativeInputQueue(directory))
        {
            Assert.False(Directory.Exists(directory));
            await queue.AppendAsync([first, second], default);
            Assert.Equal([first.CommandId, second.CommandId], (await queue.PeekAsync(default))!.Sources.Select(value => value.CommandId));
        }
        await using (var queue = new EsDailyNativeInputQueue(directory))
        {
            var retry = (await queue.PeekAsync(default))!;
            Assert.Equal(2, retry.Sources.Length);
            await queue.AppendAsync([first, second], default);
            await queue.AcknowledgeAsync(retry, default);
            Assert.Null(await queue.PeekAsync(default));
        }
        await using (var queue = new EsDailyNativeInputQueue(directory))
        {
            await queue.AppendAsync([first, second], default);
            Assert.Null(await queue.PeekAsync(default));
            await queue.AppendAsync([Source(3)], default);
            Assert.Equal(3, Assert.Single((await queue.PeekAsync(default))!.Sources).SourceCursor!.Ordinal);
        }
    }

    [Fact]
    public async Task Durable_append_before_capture_checkpoint_is_recovered_from_original_WAL_without_a_gap()
    {
        await using (var queue = new EsDailyNativeInputQueue(directory)) await queue.AppendAsync([Source(1), Source(2)], default);
        File.Delete(Path.Combine(directory, "capture-checkpoint.json"));
        await using var recovered = new EsDailyNativeInputQueue(directory);
        await recovered.AppendAsync([Source(3)], default);
        var original = (await recovered.PeekAsync(default))!;
        Assert.Equal(2, original.Sources.Length);
        await recovered.AcknowledgeAsync(original, default);
        Assert.Equal(3, Assert.Single((await recovered.PeekAsync(default))!.Sources).SourceCursor!.Ordinal);
    }

    [Fact]
    public async Task Failed_checkpoint_publication_reopens_and_recovers_the_committed_append_in_the_same_process()
    {
        await using var queue = new EsDailyNativeInputQueue(directory);
        await queue.AppendAsync([Source(1)], default);
        var checkpoint = Path.Combine(directory, "capture-checkpoint.json");
        File.Delete(checkpoint);
        Directory.CreateDirectory(checkpoint);
        var failure = await Record.ExceptionAsync(() => queue.AppendAsync([Source(2)], default).AsTask());
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        Directory.Delete(checkpoint);
        await queue.AppendAsync([Source(2), Source(3)], default);
        var ordinals = new List<long>();
        while (await queue.PeekAsync(default) is { } lease)
        {
            ordinals.AddRange(lease.Sources.Select(source => source.SourceCursor!.Ordinal));
            await queue.AcknowledgeAsync(lease, default);
        }
        Assert.Equal([1L, 2L, 3L], ordinals);
    }

    [Fact]
    public async Task Failed_open_does_not_leave_a_partially_initialized_queue_usable()
    {
        Directory.CreateDirectory(directory);
        var checkpoint = Path.Combine(directory, "capture-checkpoint.json");
        await File.WriteAllTextAsync(checkpoint, "invalid checkpoint");
        await using var queue = new EsDailyNativeInputQueue(directory);
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => queue.PeekAsync(default));
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => queue.PeekAsync(default));
        File.Delete(checkpoint);
        await queue.AppendAsync([Source(1)], default);
        Assert.Single((await queue.PeekAsync(default))!.Sources);
    }

    [Fact]
    public async Task Changed_source_gap_and_unowned_acknowledgement_cannot_discard_pending_inputs()
    {
        var original = Source(1);
        await using var queue = new EsDailyNativeInputQueue(directory);
        await queue.AppendAsync([original], default);
        await Assert.ThrowsAsync<InvalidDataException>(() => queue.AppendAsync([original with { FuturesPrice = 6001 }], default).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => queue.AppendAsync([Source(3)], default).AsTask());
        var lease = (await queue.PeekAsync(default))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.AcknowledgeAsync(lease with {
            Position = lease.Position with { EndOffset = lease.Position.EndOffset + 1 } }, default));
        Assert.Equal(original.FuturesPrice, Assert.Single((await queue.PeekAsync(default))!.Sources).FuturesPrice);
    }
}
