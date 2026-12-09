using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class VerifiedReplayArchiveTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "IFM-VerifiedReplayArchive", Guid.NewGuid().ToString("N"));
    readonly byte[] original = "DBN-test-immutable-archive"u8.ToArray();
    string Source => Path.Combine(root, "source.dbn");
    string Hash => Convert.ToHexStringLower(SHA256.HashData(original));
    public VerifiedReplayArchiveTests() { Directory.CreateDirectory(root); File.WriteAllBytes(Source, original); }

    [Fact]
    public async Task VerifiedHandleStartsAtZeroAndPreventsSourceMutationUntilDisposed()
    {
        await using (var archive = await VerifiedReplayArchive.OpenAsync(Source, original.Length, Hash, CancellationToken.None))
        {
            Assert.Equal(0, archive.Input.Position);
            Assert.Equal(Hash, archive.Sha256);
            Assert.False(archive.Input.CanWrite);
            using var copied = new MemoryStream();
            await archive.Input.CopyToAsync(copied);
            Assert.Equal(original, copied.ToArray());
            if (OperatingSystem.IsWindows())
            {
                Assert.Throws<IOException>(() => File.WriteAllText(Source, "changed"));
                Assert.Throws<IOException>(() => File.Delete(Source));
            }
        }
        File.WriteAllText(Source, "released");
        Assert.Equal("released", File.ReadAllText(Source));
    }

    [Fact]
    public async Task ChangedSourceFailsBeforeDecoderAdmissionAndReleasesHandle()
    {
        File.WriteAllBytes(Source, original.Select(value => (byte)(value ^ 1)).ToArray());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedReplayArchive.OpenAsync(Source, original.Length, Hash, CancellationToken.None));
        Assert.Equal("REPLAY.ARCHIVE_HASH_CHANGED", error.Message);
        File.WriteAllBytes(Source, original); // Verification failure must release the lease.
    }

    [Fact]
    public async Task TruncatedSourceAndCancelledVerificationReleaseSource()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => VerifiedReplayArchive.OpenAsync(Source, original.Length + 1, Hash, CancellationToken.None));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VerifiedReplayArchive.OpenAsync(Source, original.Length, Hash, stop.Token));
        File.Delete(Source);
        Assert.False(File.Exists(Source));
    }

    [Fact]
    public async Task UnfrozenIdentityIsRejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedReplayArchive.OpenAsync("relative.dbn", original.Length, Hash, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedReplayArchive.OpenAsync(Source, original.Length, "missing", CancellationToken.None));
    }
    public void Dispose() => Directory.Delete(root, recursive: true);
}
