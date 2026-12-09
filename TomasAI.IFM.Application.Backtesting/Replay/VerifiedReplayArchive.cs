using System.Security.Cryptography;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>
/// Holds the same read-only Windows file handle from verification through decoding.
/// FileShare.Read denies concurrent writers/deletion instead of reopening by path
/// after a successful hash check. The decoder owns stream position, not this lease.
/// </summary>
public sealed class VerifiedReplayArchive : IAsyncDisposable
{
    readonly FileStream source;
    VerifiedReplayArchive(FileStream source, string sha256) => (this.source, Sha256) = (source, sha256);
    public Stream Input => source;
    public string Sha256 { get; }
    public long Length => source.Length;

    public static async Task<VerifiedReplayArchive> OpenAsync(string absolutePath, long expectedLength,
        string expectedSha256, CancellationToken physicalCancellation)
    {
        if (!Path.IsPathFullyQualified(absolutePath)) throw new ArgumentException("An absolute source archive path is required.", nameof(absolutePath));
        if (expectedLength < 8 || expectedSha256 is not { Length: 64 } || !expectedSha256.All(char.IsAsciiHexDigitLower))
            throw new ArgumentException("A frozen archive length and SHA-256 are required.");
        physicalCancellation.ThrowIfCancellationRequested();
        var file = new FileStream(Path.GetFullPath(absolutePath), new FileStreamOptions
        {
            Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan, BufferSize = 128 * 1024
        });
        try
        {
            if (file.Length != expectedLength) throw new InvalidDataException("REPLAY.ARCHIVE_LENGTH_CHANGED");
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, physicalCancellation).ConfigureAwait(false));
            if (!string.Equals(actual, expectedSha256, StringComparison.Ordinal)) throw new InvalidDataException("REPLAY.ARCHIVE_HASH_CHANGED");
            file.Position = 0;
            return new(file, actual);
        }
        catch { await file.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public ValueTask DisposeAsync() => source.DisposeAsync();
}
