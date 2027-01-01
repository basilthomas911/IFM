using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.Storage;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Testing;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class RawFuturesArchiveRetentionTests
{
    sealed class Fixture : IDisposable
    {
        readonly string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ifm-sf03-" + Guid.NewGuid().ToString("N"));
        public string Path { get; }
        public RawFuturesStorageBatch Original { get; }
        public RawFuturesStorageOptions Options { get; }
        public RawFuturesArchiveRetention Retention => new(Options);
        public Fixture(bool seal = true)
        {
            Options = new() { Directory = System.IO.Path.Combine(root, "spool"), ArchiveDirectory = System.IO.Path.Combine(root, "archive") };
            Original = RawFuturesJournalFixture.Batch(4, true);
            Path = RawFuturesJournalFixture.Write(Options.Directory, Original);
            if (seal) { using var file = new FileStream(Path, FileMode.Append, FileAccess.Write); file.Write(new byte[4]); file.Flush(true); }
        }
        public async Task PublishAsync()
        {
            while (true)
            {
                var result = await RawFuturesJournal.ReadAsync(Path, 64, default);
                if (result.Batch is { } batch) RawFuturesJournal.CommitCursor(Path, new(batch.SourceEpoch, batch.EndOffset, batch.Records[^1].Ordinal));
                if (result.Complete) break;
            }
        }
        public RawFuturesStoragePublisher Publisher() => new(Options, new RawFuturesStorageTransport(Options, null!), NullLogger<RawFuturesStoragePublisher>.Instance);
        public void Dispose() { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Inactive_sealed_or_clean_EOF_retains_exact_original_and_replays_without_owner_or_publication_cursor(bool seal)
    {
        using var fixture = new Fixture(seal); await fixture.PublishAsync();
        var original = File.ReadAllBytes(fixture.Path);
        using var proof = await fixture.Retention.RetainCompletedAsync(fixture.Path);
        Assert.NotNull(proof); Assert.True(File.Exists(fixture.Path));
        Assert.Equal(original, File.ReadAllBytes(proof.ArchivePath));
        proof.RemoveSpoolCopy();
        Assert.False(File.Exists(fixture.Path)); Assert.False(File.Exists(fixture.Path + ".cursor"));
        Assert.False(File.Exists(System.IO.Path.ChangeExtension(fixture.Path, ".owner")));
        Assert.False(File.Exists(System.IO.Path.ChangeExtension(proof.ArchivePath, ".owner")));
        var found = fixture.Retention.Discover(); Assert.Single(found); Assert.Equal(proof.ArchivePath, found[0]);
        for (var run = 0; run < 2; run++)
        {
            await using var reader = await RawFuturesArchiveRetention.OpenRetainedAsync(proof.ArchivePath);
            var rows = new List<RawFuturesStorageRecord>();
            while (true)
            {
                var result = await reader.ReadNextAsync(2);
                if (result.Batch is { } batch) rows.AddRange(batch.Records);
                if (result.Complete) break;
            }
            Assert.Equal(fixture.Original.Records.Length, rows.Count);
            for (var index = 0; index < rows.Count; index++)
            {
                Assert.Equal(fixture.Original.Records[index].Ordinal, rows[index].Ordinal);
                Assert.Equal(fixture.Original.Records[index].Kind, rows[index].Kind);
                Assert.Equal(fixture.Original.Records[index].PhysicalGeneration, rows[index].PhysicalGeneration);
                Assert.Equal(fixture.Original.Records[index].Payload, rows[index].Payload);
            }
        }
        Assert.False(File.Exists(proof.ArchivePath + ".cursor"));
    }

    [Fact]
    public async Task Broker_acknowledgment_alone_and_a_failed_archive_copy_never_remove_the_spool()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        var parent = System.IO.Path.GetDirectoryName(fixture.Options.ArchiveDirectory!)!;
        File.WriteAllText(fixture.Options.ArchiveDirectory!, "this path cannot be an archive directory");
        await Assert.ThrowsAnyAsync<IOException>(() => fixture.Retention.RetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.True(File.Exists(fixture.Path + ".cursor"));
        Assert.True(File.Exists(System.IO.Path.ChangeExtension(fixture.Path, ".owner")));
    }

    [Fact]
    public async Task Source_without_complete_publication_cursor_cannot_be_released()
    {
        using var fixture = new Fixture();
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Retention.RetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.Empty(fixture.Retention.Discover());
    }

    [Fact]
    public async Task Active_native_owner_prevents_handoff_even_when_seal_is_present()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        using var owner = new FileStream(System.IO.Path.ChangeExtension(fixture.Path, ".owner"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(await fixture.Retention.RetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.Empty(fixture.Retention.Discover());
    }

    [Fact]
    public async Task Snapshot_lease_acquired_during_copy_prevents_final_spool_cleanup()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        using var publisher = fixture.Publisher();
        publisher.RetainSegment = async (path, token) =>
        {
            var proof = await fixture.Retention.RetainCompletedAsync(path, token);
            publisher.HoldSnapshotRetention(44); return proof;
        };
        Assert.False(await publisher.TryRetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.Single(fixture.Retention.Discover());
        publisher.ReleaseSnapshotRetention(44); publisher.RetainSegment = null;
        Assert.True(await publisher.TryRetainCompletedAsync(fixture.Path));
        Assert.False(File.Exists(fixture.Path));
    }

    [Fact]
    public async Task Interrupted_pending_copy_and_published_archive_without_cleanup_resume_idempotently()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        System.IO.Directory.CreateDirectory(fixture.Retention.ArchiveDirectory);
        var archive = System.IO.Path.Combine(fixture.Retention.ArchiveDirectory, System.IO.Path.GetFileName(fixture.Path));
        await File.WriteAllBytesAsync(archive + ".pending", [1, 2]);
        Assert.Empty(fixture.Retention.Discover());
        using (var first = await fixture.Retention.RetainCompletedAsync(fixture.Path)) Assert.NotNull(first);
        Assert.True(File.Exists(fixture.Path)); Assert.Single(fixture.Retention.Discover());
        File.Delete(archive + ".receipt"); // Process lost after file publication but before receipt publication.
        using var second = await fixture.Retention.RetainCompletedAsync(fixture.Path);
        Assert.NotNull(second); second.RemoveSpoolCopy();
        Assert.False(File.Exists(fixture.Path)); Assert.Single(fixture.Retention.Discover());
    }

    [Fact]
    public async Task Corrupt_existing_archive_is_never_overwritten_and_spool_is_preserved()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        System.IO.Directory.CreateDirectory(fixture.Retention.ArchiveDirectory);
        var archive = System.IO.Path.Combine(fixture.Retention.ArchiveDirectory, System.IO.Path.GetFileName(fixture.Path));
        await File.WriteAllBytesAsync(archive, [1, 2]);
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Retention.RetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(archive));
    }

    [Fact]
    public async Task Partial_retired_tail_is_not_archived()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        using (var file = new FileStream(fixture.Path, FileMode.Open, FileAccess.ReadWrite))
        { file.SetLength(file.Length - 2); file.Flush(true); }
        await Assert.ThrowsAsync<EndOfStreamException>(() => fixture.Retention.RetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.Empty(fixture.Retention.Discover());
    }

    [Fact]
    public async Task Bad_original_record_checksum_is_preserved_in_spool_and_never_published_as_an_archive()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        var bytes = File.ReadAllBytes(fixture.Path); bytes[53] ^= 1; File.WriteAllBytes(fixture.Path, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Retention.RetainCompletedAsync(fixture.Path));
        Assert.True(File.Exists(fixture.Path)); Assert.Empty(fixture.Retention.Discover());
    }

    [Fact]
    public async Task Cancelled_handoff_preserves_source_and_releases_owner_for_retry()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        using var stopping = new CancellationTokenSource(); stopping.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Retention.RetainCompletedAsync(fixture.Path, stopping.Token));
        Assert.True(File.Exists(fixture.Path)); Assert.Empty(fixture.Retention.Discover());
        using var proof = await fixture.Retention.RetainCompletedAsync(fixture.Path);
        Assert.NotNull(proof); proof.RemoveSpoolCopy();
    }

    [Fact]
    public void Archive_root_must_be_outside_native_spool_capacity_accounting()
    {
        using var fixture = new Fixture();
        Assert.Throws<InvalidOperationException>(() => (fixture.Options with { ArchiveDirectory = fixture.Options.Directory }).Validate());
        Assert.Throws<InvalidOperationException>(() => (fixture.Options with { ArchiveDirectory = System.IO.Path.Combine(fixture.Options.Directory, "archive") }).Validate());
        fixture.Options.Validate();
        Assert.False(fixture.Retention.ArchiveDirectory.StartsWith(fixture.Options.Directory + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Retained_reader_validates_receipt_and_keeps_verified_handle_for_all_batches()
    {
        using var fixture = new Fixture(); await fixture.PublishAsync();
        string archive;
        using (var proof = await fixture.Retention.RetainCompletedAsync(fixture.Path)) { Assert.NotNull(proof); archive = proof.ArchivePath; proof.RemoveSpoolCopy(); }
        await using (var reader = await RawFuturesArchiveRetention.OpenRetainedAsync(archive))
        {
            var first = await reader.ReadNextAsync(1); Assert.NotNull(first.Batch);
            if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => File.Open(archive, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());
            var second = await reader.ReadNextAsync(1); Assert.Equal(2, second.Batch!.Records[0].Ordinal);
        }
        var bytes = File.ReadAllBytes(archive); bytes[^1] ^= 1; File.WriteAllBytes(archive, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => RawFuturesArchiveRetention.OpenRetainedAsync(archive));
    }
}
