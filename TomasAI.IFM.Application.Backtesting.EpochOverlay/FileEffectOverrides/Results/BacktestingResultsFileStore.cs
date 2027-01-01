using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.ResultViews;

public sealed record BacktestingResultsArtifact(string Path, long Bytes, string Sha256, string Revision,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Qualifier = null)
{
    public const string QualifiedLivePrefix = "LastQualifiedCommittedPrefix_NotFinalReconciliation";
    public const string FinalObservationUnavailable = "FinalResultsObservationUnavailable_LastQualifiedCommittedPrefix";
}

/// <summary>Immutable publication files; HTTP readers cannot cause database or actor work.</summary>
public sealed class BacktestingResultsFileStore(string directory, Guid runId, long generation)
{
    readonly Queue<BacktestingResultsArtifact> retained = new();
    long retainedBytes;
    const long MaximumRetainedBytes = 256L * 1024 * 1024;
    public async Task<BacktestingResultsArtifact?> ReadCurrentArtifactAsync(CancellationToken token)
    {
        var data = await ReadAsync(null, token).ConfigureAwait(false);
        if (data is null) return null;
        var path = Path.Combine(directory, data.Scope.Revision + ".json");
        var bytes = await ReadBounded(path, BacktestingResultsDataReader.MaximumBytes, token).ConfigureAwait(false);
        return new(path, bytes.Length, Hash(bytes), data.Scope.Revision);
    }
    public async Task<BacktestingResultsArtifact> PublishAsync(BacktestingResultsData data, CancellationToken token)
    {
        BacktestingResultsDataReader.Validate(data, runId, generation);
        Directory.CreateDirectory(directory);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, BacktestingResultsDataReader.Json);
        if (bytes.Length > BacktestingResultsDataReader.MaximumBytes) throw new InvalidDataException("BACKTEST.RESULTS.ARTIFACT_BOUND");
        var path = Path.Combine(directory, data.Scope.Revision + ".json");
        var artifact = new BacktestingResultsArtifact(path, bytes.Length, Hash(bytes), data.Scope.Revision);
        await WriteOrVerify(path, bytes, token).ConfigureAwait(false);
        var temporary = Path.Combine(directory, "current." + data.Scope.Revision + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(artifact, BacktestingResultsDataReader.Json), token).ConfigureAwait(false);
            File.Move(temporary, Path.Combine(directory, "current.json"), true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        if (!retained.Any(item => item.Revision == artifact.Revision))
        { retained.Enqueue(artifact); retainedBytes += artifact.Bytes; }
        while (retained.Count > 120 || retainedBytes > MaximumRetainedBytes)
        {
            var old = retained.Dequeue(); retainedBytes -= old.Bytes;
            if (old.Revision != artifact.Revision) File.Delete(Path.Combine(directory, old.Revision + ".json"));
        }
        return artifact;
    }

    public async Task<BacktestingResultsData?> ReadAsync(string? revision, CancellationToken token)
    {
        BacktestingResultsArtifact? current = null;
        if (revision is null)
        {
            var pointer = Path.Combine(directory, "current.json");
            if (!File.Exists(pointer)) return null;
            current = JsonSerializer.Deserialize<BacktestingResultsArtifact>(await ReadBounded(pointer, 4096, token).ConfigureAwait(false), BacktestingResultsDataReader.Json)
                ?? throw new InvalidDataException("BACKTEST.RESULTS.POINTER_INVALID");
            revision = current.Revision;
        }
        if (revision.Length != 64 || !revision.All(char.IsAsciiHexDigitLower)) throw new ArgumentException("BACKTEST.RESULTS.REVISION_FENCED");
        var path = Path.Combine(directory, revision + ".json");
        if (!File.Exists(path)) throw new ArgumentException("BACKTEST.RESULTS.REVISION_FENCED");
        byte[] bytes;
        try { bytes = await ReadBounded(path, BacktestingResultsDataReader.MaximumBytes, token).ConfigureAwait(false); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        { throw new ArgumentException("BACKTEST.RESULTS.REVISION_FENCED", error); }
        if (current is not null && (current.Path != path || current.Bytes != bytes.Length || current.Sha256 != Hash(bytes)))
            throw new InvalidDataException("BACKTEST.RESULTS.POINTER_CHANGED");
        var data = JsonSerializer.Deserialize<BacktestingResultsData>(bytes, BacktestingResultsDataReader.Json)
            ?? throw new InvalidDataException("BACKTEST.RESULTS.SNAPSHOT_INVALID");
        BacktestingResultsDataReader.Validate(data, runId, generation);
        if (data.Scope.Revision != revision) throw new InvalidDataException("BACKTEST.RESULTS.REVISION_CHANGED");
        return data;
    }

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static async Task<byte[]> ReadBounded(string path, int maximum, CancellationToken token)
    {
        await using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (file.Length is < 1 || file.Length > maximum) throw new InvalidDataException("BACKTEST.RESULTS.FILE_BOUND");
        var bytes = new byte[checked((int)file.Length)]; await file.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        if (file.Length != bytes.Length) throw new InvalidDataException("BACKTEST.RESULTS.FILE_CHANGED");
        return bytes;
    }
    public static async Task WriteOrVerify(string path, byte[] bytes, CancellationToken token)
    {
        if (File.Exists(path))
        {
            if (!(await ReadBounded(path, BacktestingResultsDataReader.MaximumBytes, token).ConfigureAwait(false)).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("BACKTEST.RESULTS.IMMUTABLE_ARTIFACT_CHANGED");
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".writing";
        try
        {
            await using (var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await file.WriteAsync(bytes, token).ConfigureAwait(false);
                await file.FlushAsync(token).ConfigureAwait(false);
            }
            File.Move(temporary, path, false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
