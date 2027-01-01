using System.Buffers.Binary;
using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

namespace TomasAI.IFM.Application.MarketData.Storage;

/// <summary>Background handoff of inactive source segments to immutable files. Broker acknowledgment is not archive evidence.</summary>
public sealed class RawFuturesArchiveRetention(RawFuturesStorageOptions options)
{
    const int ReceiptLength = 72;
    public string ArchiveDirectory => options.ResolvedArchiveDirectory;

    /// <summary>Copies/verifies an inactive, fully published journal. The returned owner must be retained through final cleanup.</summary>
    public async Task<RetainedSegment?> RetainCompletedAsync(string spoolPath, CancellationToken token = default)
    {
        options.Validate();
        var source = Path.GetFullPath(spoolPath);
        if (!string.Equals(Path.GetDirectoryName(source), Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Directory)), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(source), ".wal", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only an exact journal in the configured spool can be retained.", nameof(spoolPath));
        var ownerPath = Path.ChangeExtension(source, ".owner");
        RejectLink(source); RejectLink(ownerPath);
        if (!File.Exists(ownerPath)) throw new InvalidDataException("Raw journal ownership evidence is missing.");
        FileStream owner;
        try { owner = new(ownerPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; } // A native generation still owns this segment; never copy/delete its active file.
        FileStream? archiveLease = null;
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var summary = await ValidateAsync(input, token).ConfigureAwait(false);
            var cursor = RawFuturesJournal.LoadCursor(source, summary.Epoch);
            if (cursor.Offset != summary.RecordEnd || cursor.Ordinal != summary.Ordinal)
                throw new InvalidOperationException("Raw journal publication is not complete; archive retention cannot release its spool.");
            input.Position = 0;
            var digest = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
            System.IO.Directory.CreateDirectory(ArchiveDirectory);
            var archive = Path.Combine(ArchiveDirectory, Path.GetFileName(source));
            var pending = archive + ".pending";
            RejectLink(archive); RejectLink(pending); RejectLink(archive + ".receipt"); RejectLink(archive + ".receipt.pending");
            if (!File.Exists(archive))
            {
                input.Position = 0;
                await using (var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await input.CopyToAsync(output, 65536, token).ConfigureAwait(false);
                    await output.FlushAsync(token).ConfigureAwait(false);
                    output.Flush(true);
                }
                await using (await OpenVerifiedBytesAsync(pending, input.Length, digest, token).ConfigureAwait(false)) { }
                File.Move(pending, archive, overwrite: false);
            }
            archiveLease = await OpenVerifiedBytesAsync(archive, input.Length, digest, token).ConfigureAwait(false);
            var receipt = new byte[ReceiptLength]; "IFMRET01"u8.CopyTo(receipt);
            summary.Epoch.TryWriteBytes(receipt.AsSpan(8));
            BinaryPrimitives.WriteInt64LittleEndian(receipt.AsSpan(24), input.Length);
            BinaryPrimitives.WriteInt64LittleEndian(receipt.AsSpan(32), summary.Ordinal);
            digest.CopyTo(receipt, 40);
            var receiptPath = archive + ".receipt";
            await using (var output = new FileStream(receiptPath + ".pending", FileMode.Create, FileAccess.Write, FileShare.None))
            { await output.WriteAsync(receipt, token).ConfigureAwait(false); output.Flush(true); }
            File.Move(receiptPath + ".pending", receiptPath, overwrite: true);
            return new(source, archive, summary.Epoch, summary.Ordinal, owner, archiveLease);
        }
        catch { if (archiveLease is not null) await archiveLease.DisposeAsync().ConfigureAwait(false); await owner.DisposeAsync().ConfigureAwait(false); throw; }
    }

    /// <summary>Discovers only published retained files; pending copies are never historical inputs.</summary>
    public IReadOnlyList<string> Discover()
        => !System.IO.Directory.Exists(ArchiveDirectory) ? [] : System.IO.Directory.EnumerateFiles(ArchiveDirectory, "*.wal.receipt")
            .Select(path => path[..^8]).Where(File.Exists).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Validates a retained receipt once and holds a read-only handle throughout cursor-independent enumeration.</summary>
    public static async Task<RawFuturesRetainedJournalReader> OpenRetainedAsync(string archivePath, CancellationToken token = default)
    {
        var path = Path.GetFullPath(archivePath);
        RejectLink(path); RejectLink(path + ".receipt");
        var receipt = await File.ReadAllBytesAsync(path + ".receipt", token).ConfigureAwait(false);
        if (receipt.Length != ReceiptLength || !receipt.AsSpan(0, 8).SequenceEqual("IFMRET01"u8))
            throw new InvalidDataException("Retained raw receipt is invalid.");
        var size = BinaryPrimitives.ReadInt64LittleEndian(receipt.AsSpan(24));
        var ordinal = BinaryPrimitives.ReadInt64LittleEndian(receipt.AsSpan(32));
        var epoch = new Guid(receipt.AsSpan(8, 16));
        if (size < 24 || ordinal < 0 || epoch == Guid.Empty) throw new InvalidDataException("Retained raw receipt bounds are invalid.");
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (input.Length != size || !CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(input, token).ConfigureAwait(false), receipt.AsSpan(40).ToArray()))
                throw new InvalidDataException("Retained raw file differs from its publication receipt.");
            input.Position = 0;
            var summary = await ValidateAsync(input, token).ConfigureAwait(false);
            if (summary.Epoch != epoch || summary.Ordinal != ordinal) throw new InvalidDataException("Retained journal identity differs from receipt.");
            return new(epoch, input);
        }
        catch { await input.DisposeAsync().ConfigureAwait(false); throw; }
    }

    static async Task<FileStream> OpenVerifiedBytesAsync(string path, long length, byte[] expected, CancellationToken token)
    {
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (input.Length != length || !CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(input, token).ConfigureAwait(false), expected))
                throw new InvalidDataException("Retained archive conflicts with the original source journal.");
            return input;
        }
        catch { await input.DisposeAsync().ConfigureAwait(false); throw; }
    }

    static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null || File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Raw journal retention does not follow symbolic file links.");
    }

    static async Task<(Guid Epoch, long Ordinal, long RecordEnd)> ValidateAsync(FileStream input, CancellationToken token)
    {
        var header = new byte[24]; await input.ReadExactlyAsync(header, token).ConfigureAwait(false);
        if (!header.AsSpan(0, 8).SequenceEqual("IFMRAW01"u8)) throw new InvalidDataException("Unknown raw journal version.");
        var epoch = new Guid(header.AsSpan(8));
        if (epoch == Guid.Empty) throw new InvalidDataException("Raw journal epoch is empty.");
        long ordinal = 0, recordEnd = 24;
        var length = new byte[4];
        var record = new byte[16409]; var digest = new byte[32]; var computed = new byte[32];
        while (input.Position < input.Length)
        {
            await input.ReadExactlyAsync(length, token).ConfigureAwait(false);
            var size = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (size == 0)
            {
                if (input.Position != input.Length) throw new InvalidDataException("Raw journal has data after its seal.");
                return (epoch, ordinal, recordEnd);
            }
            if (size is < 26 or > 16409) throw new InvalidDataException("Raw journal record length is invalid.");
            await input.ReadExactlyAsync(record.AsMemory(0, size), token).ConfigureAwait(false); await input.ReadExactlyAsync(digest, token).ConfigureAwait(false);
            SHA256.HashData(record.AsSpan(0, size), computed);
            if (!CryptographicOperations.FixedTimeEquals(computed, digest) || record[0] is not (1 or 2)
                || BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(17)) != ordinal + 1)
                throw new InvalidDataException("Raw journal record checksum or source ordinal is invalid.");
            ordinal++; recordEnd = input.Position;
        }
        return (epoch, ordinal, recordEnd); // Normal native shutdown can leave a valid inactive EOF without a seal.
    }

    /// <summary>Keeps original native ownership locked until guarded spool cleanup or abandonment.</summary>
    public sealed class RetainedSegment : IDisposable
    {
        readonly string source;
        readonly FileStream archiveLease;
        FileStream? ownerLease;
        internal RetainedSegment(string source, string archive, Guid epoch, long ordinal, FileStream owner, FileStream archiveLease)
        { this.source = source; this.archiveLease = archiveLease; ownerLease = owner; ArchivePath = archive; Epoch = epoch; Ordinal = ordinal; }
        public string ArchivePath { get; }
        public Guid Epoch { get; }
        public long Ordinal { get; }
        public void RemoveSpoolCopy()
        {
            ObjectDisposedException.ThrowIf(ownerLease is null, this);
            // Called only inside the publisher's snapshot-retention gate, after archive verification.
            File.Delete(source); File.Delete(source + ".cursor");
            Dispose(); File.Delete(Path.ChangeExtension(source, ".owner"));
        }
        public void Dispose() { ownerLease?.Dispose(); ownerLease = null; archiveLease.Dispose(); }
    }
}

/// <summary>One immutable archive read, with a private cursor that never changes publication progress or owner evidence.</summary>
public sealed class RawFuturesRetainedJournalReader : IAsyncDisposable
{
    readonly FileStream immutableHandle;
    readonly SemaphoreSlim gate = new(1, 1);
    RawFuturesJournal.Cursor cursor;
    bool disposed;
    internal RawFuturesRetainedJournalReader(Guid epoch, FileStream immutableHandle)
    { this.immutableHandle = immutableHandle; cursor = new(epoch, 24, 0); }
    public async Task<(RawFuturesStorageBatch? Batch, bool Complete)> ReadNextAsync(int count = 64, CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var result = await RawFuturesJournal.ReadRetainedAsync(immutableHandle, count, cursor, token).ConfigureAwait(false);
            if (result.Batch is { } batch) cursor = new(batch.SourceEpoch, batch.EndOffset, batch.Records[^1].Ordinal);
            return result;
        }
        finally { gate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { if (!disposed) { disposed = true; await immutableHandle.DisposeAsync().ConfigureAwait(false); } }
        finally { gate.Release(); }
    }
}
