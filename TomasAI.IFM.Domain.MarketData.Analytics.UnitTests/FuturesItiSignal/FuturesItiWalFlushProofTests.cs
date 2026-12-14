using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Security.Cryptography;
using System.Buffers.Binary;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

[CollectionDefinition("ITI WAL disk flush", DisableParallelization = true)]
public sealed class ItiWalDiskFlushCollection;

[Collection("ITI WAL disk flush")]
public sealed class FuturesItiWalFlushProofTests
{
    sealed class Counts : IDisposable
    {
        readonly MeterListener listener = new();
        readonly ConcurrentDictionary<string,long> counts = new();
        internal Counts()
        {
            listener.InstrumentPublished = (instrument, owner) =>
            { if (instrument.Meter.Name == "TomasAI.IFM.Domain.MarketData.Analytics.ItiInputWal") owner.EnableMeasurementEvents(instrument); };
            listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            {
                var reason = ""; var outcome = "";
                foreach (var tag in tags) { if (tag.Key == "reason") reason = tag.Value?.ToString(); if (tag.Key == "outcome") outcome = tag.Value?.ToString(); }
                counts.AddOrUpdate(instrument.Name + ":" + reason + ":" + outcome, value, (_, prior) => prior + value);
            });
            listener.Start();
        }
        internal long Flush(string reason) => counts.GetValueOrDefault("ifm.iti.wal.flush:" + reason + ":completed");
        internal long Reused => counts.GetValueOrDefault("ifm.iti.wal.flush.reused:ack:");
        public void Dispose() => listener.Dispose();
    }
    static string Root() => Path.Combine(Path.GetTempPath(), "ifm-wal-flush-" + Guid.NewGuid().ToString("N"));
    static byte[] Payload(int size = 1303) => Enumerable.Range(0, size).Select(i => (byte)(i % 251)).ToArray();
    static async Task<List<FuturesItiInputWal.Record>> Rows(FuturesItiInputWal wal)
    { var rows = new List<FuturesItiInputWal.Record>(); await foreach (var row in wal.ReplayAsync()) rows.Add(row); return rows; }

    [Fact]
    public async Task Successful_append_and_exact_ack_use_one_disk_flush_and_preserve_reclamation()
    {
        var root = Root(); using var counts = new Counts();
        try
        {
            await using var wal = new FuturesItiInputWal(root);
            for (var i = 0; i < 8; i++)
            {
                var bytes = Payload(); var position = await wal.AppendAsync(bytes, default);
                Assert.Equal(bytes, Assert.Single(await Rows(wal)).Payload);
                await wal.AcknowledgeAsync(position); Assert.Empty(await Rows(wal)); Assert.Equal(0, wal.RetainedAndReservedBytes);
            }
            Assert.Equal(8, counts.Flush("append")); Assert.Equal(8, counts.Reused); Assert.Equal(0, counts.Flush("ack"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Reopened_writer_has_no_in_memory_durability_proof_and_must_flush_before_reclamation()
    {
        var root = Root(); using var counts = new Counts(); FuturesItiInputWal.Position position;
        try
        {
            var bytes = Payload();
            await using (var wal = new FuturesItiInputWal(root)) position = await wal.AppendAsync(bytes, default);
            await using (var cold = new FuturesItiInputWal(root))
            {
                Assert.Equal(bytes, Assert.Single(await Rows(cold)).Payload);
                await cold.AcknowledgeAsync(position); Assert.Empty(await Rows(cold));
            }
            Assert.Equal(1, counts.Flush("append")); Assert.Equal(1, counts.Flush("ack")); Assert.Equal(0, counts.Reused);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Changed_writer_offset_cannot_reuse_an_earlier_flush_proof()
    {
        var root = Root(); using var counts = new Counts();
        try
        {
            await using var wal = new FuturesItiInputWal(root); var first = await wal.AppendAsync(Payload(), default);
            // Deliberate storage-fault boundary: valid extra bytes were written without the normal durable append.
            var writer = (FileStream)typeof(FuturesItiInputWal).GetField("writer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wal)!;
            var extra = Payload(100); var frame = new byte[36 + extra.Length]; BinaryPrimitives.WriteInt32LittleEndian(frame, extra.Length);
            SHA256.HashData(extra).CopyTo(frame, 4); extra.CopyTo(frame, 36); writer.Write(frame);
            await wal.AcknowledgeAsync(new(first.Segment, writer.Position));
            Assert.Equal(1, counts.Flush("ack")); Assert.Equal(0, counts.Reused); Assert.Empty(await Rows(wal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Rollover_keeps_all_required_append_flushes_and_replay_bytes()
    {
        var root = Root(); using var counts = new Counts();
        try
        {
            await using var wal = new FuturesItiInputWal(root, 1024); var bytes = Payload(1000);
            var positions = await wal.AppendBatchAsync([bytes, bytes, bytes], default);
            var rows = await Rows(wal); Assert.Equal(3, rows.Count); Assert.All(rows, row => Assert.Equal(bytes, row.Payload));
            Assert.Equal(2, counts.Flush("rollover")); Assert.Equal(1, counts.Flush("append"));
            await wal.AcknowledgeAsync(positions[^1]); Assert.Equal(1, counts.Reused); Assert.Empty(await Rows(wal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Canceled_before_admission_does_not_create_a_flush_proof_or_evict_any_original()
    {
        var root = Root(); using var counts = new Counts();
        try
        {
            await using var wal = new FuturesItiInputWal(root); var bytes = Payload(); var first = await wal.AppendAsync(bytes, default);
            using var canceled = new CancellationTokenSource(); canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await wal.AppendAsync(Payload(200), canceled.Token));
            Assert.Equal(bytes, Assert.Single(await Rows(wal)).Payload); Assert.Equal(1, counts.Flush("append"));
            await wal.AcknowledgeAsync(first); Assert.Equal(1, counts.Reused); Assert.Empty(await Rows(wal));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Torn_tail_reopen_is_rejected_without_inventing_acknowledgement_or_trimming_bytes()
    {
        var root = Root(); using var counts = new Counts();
        try
        {
            await using (var wal = new FuturesItiInputWal(root)) await wal.AppendAsync(Payload(), default);
            var path = Directory.GetFiles(root, "*.wal").Single();
            using (var file = new FileStream(path, FileMode.Append)) { file.Write([9, 0, 0, 0, 2]); file.Flush(true); }
            var before = File.ReadAllBytes(path);
            await using (var cold = new FuturesItiInputWal(root))
                await Assert.ThrowsAsync<EndOfStreamException>(async () => await Rows(cold));
            Assert.Equal(before, File.ReadAllBytes(path)); Assert.Equal(0, counts.Flush("ack")); Assert.Equal(0, counts.Reused);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Later_append_has_its_own_proof_and_partial_ack_cannot_retire_the_active_writer()
    {
        var root = Root(); using var counts = new Counts();
        try
        {
            await using var wal = new FuturesItiInputWal(root); var bytes = Payload(); var first = await wal.AppendAsync(bytes, default);
            var second = await wal.AppendAsync(bytes, default); await wal.AcknowledgeAsync(first);
            Assert.Equal(2, (await Rows(wal)).Count); Assert.Equal(0, counts.Reused);
            await wal.AcknowledgeAsync(second); Assert.Empty(await Rows(wal));
            Assert.Equal(2, counts.Flush("append")); Assert.Equal(1, counts.Reused); Assert.Equal(0, counts.Flush("ack"));
        }
        finally { Directory.Delete(root, true); }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Throwing_counter_or_histogram_listener_cannot_change_successful_flush_and_ACK(bool histogram)
    {
        var root = Root(); var before = MetricFailures(); using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        { if (instrument.Meter.Name == "TomasAI.IFM.Domain.MarketData.Analytics.ItiInputWal") owner.EnableMeasurementEvents(instrument); };
        if (histogram) listener.SetMeasurementEventCallback<double>((_, _, _, _) => throw new IOException("Untrusted metric callback"));
        else listener.SetMeasurementEventCallback<long>((_, _, _, _) => throw new IOException("Untrusted metric callback"));
        listener.Start();
        try
        {
            await using var wal = new FuturesItiInputWal(root); var bytes = Payload(); var position = await wal.AppendAsync(bytes, default);
            Assert.Equal(bytes, Assert.Single(await Rows(wal)).Payload); await wal.AcknowledgeAsync(position);
            Assert.Empty(await Rows(wal)); Assert.Equal(0, wal.RetainedAndReservedBytes); Assert.True(MetricFailures() > before);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Throwing_listener_cannot_replace_the_actual_flush_exception()
    {
        var root = Root(); Directory.CreateDirectory(root); using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        { if (instrument.Meter.Name == "TomasAI.IFM.Domain.MarketData.Analytics.ItiInputWal") owner.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<long>((_, _, _, _) => throw new IOException("Metric callback must not replace disk error")); listener.Start();
        try
        {
            var file = new FileStream(Path.Combine(root, "disposed"), FileMode.Create); file.Dispose();
            var type = typeof(FuturesItiInputWal).Assembly.GetType("TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.FuturesItiWalMetrics")!;
            var error = Assert.Throws<TargetInvocationException>(() => type.GetMethod("Flush", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [file, "append"]));
            Assert.IsType<ObjectDisposedException>(error.InnerException);
        }
        finally { Directory.Delete(root, true); }
    }
    static long MetricFailures() => (long)typeof(FuturesItiInputWal).Assembly.GetType("TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.FuturesItiWalMetrics")!
        .GetProperty("EmissionFailures", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
}
