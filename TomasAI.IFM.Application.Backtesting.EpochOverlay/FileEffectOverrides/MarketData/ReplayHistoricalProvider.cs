using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public sealed record ReplayHistoricalProviderInput(HarnessSource Source, HistoricalProviderRequest Scope, DateTimeOffset AvailableEndUtc);

/// <summary>Provider-boundary original observations. The normal DatabentoHistoricalApi and HistoricalDataLoader
/// still own normalization, validation, durable checkpoints and replay. No live provider or stage result exists here.</summary>
public sealed class ReplayHistoricalProvider : IMarketDataHistoricalProvider, IHistoricalProviderAvailability
{
    readonly ReplayTimeProvider clock;
    readonly HarnessRunScope owner;
    readonly (ReplayHistoricalProviderInput Input, HarnessArchive<HistoricalProviderRecord> Archive)[] sources;
    readonly ConcurrentDictionary<string, PreparedJob> jobs = new(StringComparer.Ordinal);
    sealed record PreparedJob(HistoricalProviderJob Job, HistoricalProviderFile File, byte[] Bytes, HarnessRunScope Owner,
        string SourceSha256, HistoricalProviderRequest Request, DateTimeOffset PreparedAtUtc);
    public ReplayHistoricalProvider(string packageRoot, IReadOnlyList<ReplayHistoricalProviderInput> inputs, ReplayTimeProvider clock, HarnessRunScope owner)
    {
        if (inputs.Count is < 1 or > 128 || owner.RunId != clock.Identity.RunId || owner.Generation != clock.Identity.Generation)
            throw new InvalidDataException("REPLAY.HISTORY.PROVIDER_OWNER_MISMATCH");
        this.clock = clock; this.owner = owner;
        sources = inputs.Select(input => {
            var scope = input.Scope with { Symbols = (string[])input.Scope.Symbols.Clone() };
            if (input.Source.Kind != HarnessSourceKind.HistoricalProviderRecords || input.Source.Schema!="HistoricalProviderRecord.v1"
                || scope.Dataset is not ("GLBX.MDP3" or "XCBF.PITCH") || scope.StartUtc.Offset != TimeSpan.Zero || scope.EndUtc.Offset != TimeSpan.Zero
                || scope.StartUtc >= scope.EndUtc || input.AvailableEndUtc.Offset != TimeSpan.Zero || input.AvailableEndUtc > scope.EndUtc
                || input.Source.CoverageStartUtc > scope.StartUtc || input.Source.CoverageExclusiveEndUtc < scope.EndUtc
                || !Enum.IsDefined(scope.Schema) || !Enum.IsDefined(scope.Symbology) || scope.Symbols is not { Length: > 0 and <= 16 })
                throw new InvalidDataException("REPLAY.HISTORY.PROVIDER_INPUT_INVALID");
            var archive = HarnessArchive<HistoricalProviderRecord>.Open(packageRoot, input.Source);
            return (input with { Scope = scope, Source = archive.Source }, archive);
        }).ToArray();
    }
    (ReplayHistoricalProviderInput Input, HarnessArchive<HistoricalProviderRecord> Archive) Require(HistoricalProviderRequest request, DateTimeOffset? at = null)
    {
        if (request.StartUtc.Offset != TimeSpan.Zero || request.EndUtc.Offset != TimeSpan.Zero || request.StartUtc >= request.EndUtc
            || request.RecordLimit < 0 || string.IsNullOrWhiteSpace(request.RequestHash)) throw new InvalidDataException("REPLAY.HISTORY.REQUEST_INVALID");
        var matches = sources.Where(source => source.Input.Scope.Dataset == request.Dataset && source.Input.Scope.Schema == request.Schema
            && source.Input.Scope.Symbology == request.Symbology && source.Input.Scope.Symbols.SequenceEqual(request.Symbols)
            && request.StartUtc >= source.Input.Scope.StartUtc && request.EndUtc <= source.Input.Scope.EndUtc
            && source.Input.Source.AvailableAtUtc <= (at ?? clock.GetUtcNow())).ToArray();
        if (matches.Length != 1) throw new ReplayNoCoverageException("UniqueHistoricalProviderSource:" + request.Dataset + ":" + request.Schema);
        return matches[0];
    }
    HistoricalProviderRecord[] Read(HistoricalProviderRequest request, DateTimeOffset? at = null)
    {
        var cut = at ?? clock.GetUtcNow();
        if (cut.Offset != TimeSpan.Zero || cut > clock.GetUtcNow()) throw new InvalidDataException("REPLAY.HISTORY.FUTURE_JOB");
        var source = Require(request, cut);
        var records = source.Archive.ReadAvailable(cut);
        if (records.Any(row => row.Frame != request.Schema.ToString() || row.SourceUtc != row.Value.EventTimestampUtc))
            throw new InvalidDataException("REPLAY.HISTORY.RECORD_PROVENANCE_MISMATCH");
        var selected = records.Where(row => row.SourceUtc >= request.StartUtc && row.SourceUtc < request.EndUtc)
            .Select(row => row.Value).OrderBy(row => row.EventTimestampUtc).ThenBy(row => row.SourceSequence).ToArray();
        if (request.RecordLimit > 0 && selected.LongLength > request.RecordLimit)
            throw new ReplayNoCoverageException("HistoricalProviderRecordLimitWouldTruncate");
        return selected;
    }
    public ValueTask<DateTimeOffset> GetAvailableEndAsync(HistoricalProviderRequest request, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var value = Require(request).Input.AvailableEndUtc; return ValueTask.FromResult(value < clock.GetUtcNow() ? value : clock.GetUtcNow()); }
    public ValueTask<HistoricalProviderEstimate> EstimateAsync(HistoricalProviderRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); var rows = Read(request); var bytes = JsonSerializer.SerializeToUtf8Bytes(rows);
        return ValueTask.FromResult(new HistoricalProviderEstimate(0, bytes.Length, rows.LongLength, clock.GetUtcNow()));
    }
    public async ValueTask<HistoricalProviderJob> SubmitBatchAsync(HistoricalProviderRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); var source = Require(request); var at = clock.GetUtcNow();
        request = request with { Symbols = (string[])request.Symbols.Clone() };
        var rows = Read(request, at); var bytes = JsonSerializer.SerializeToUtf8Bytes(rows);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        // This is explicitly a local prepared-file job, never a claim that an online provider accepted work.
        var id = "file-replay:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{source.Input.Source.Sha256}/{request.RequestHash}/{at:O}/{hash}")));
        var file = new HistoricalProviderFile(hash, hash + ".replay.json", request.Schema, bytes.Length, hash);
        var job = new HistoricalProviderJob(id, HistoricalProviderJobState.Completed, 0, rows.LongLength, bytes.Length, 100, "");
        var prepared = new PreparedJob(job, file, bytes, owner, source.Input.Source.Sha256, request, at);
        var path = JobPath(id); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var serialized = JsonSerializer.SerializeToUtf8Bytes(prepared); var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await System.IO.File.WriteAllBytesAsync(temporary, serialized, token).ConfigureAwait(false);
        try { System.IO.File.Move(temporary, path, false); }
        catch (IOException) when (System.IO.File.Exists(path))
        { if (!System.IO.File.ReadAllBytes(path).AsSpan().SequenceEqual(serialized)) throw new InvalidDataException("REPLAY.HISTORY.PREPARED_JOB_CONFLICT"); }
        finally { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
        return jobs.GetOrAdd(id, prepared).Job;
    }
    string JobPath(string id) => id.StartsWith("file-replay:",StringComparison.Ordinal) && HarnessCaseReader.Hash(id[12..])
        ? owner.ResolveMutableFile("historical-provider-jobs/"+id[12..]+".json") : throw new InvalidDataException("REPLAY.HISTORY.JOB_IDENTITY_INVALID");
    PreparedJob Job(string id)
    {
        if (jobs.TryGetValue(id, out var value)) return value;
        var path = JobPath(id);
        if (!System.IO.File.Exists(path)) throw new ReplayNoCoverageException("HistoricalPreparedFileJob");
        var file = new FileInfo(path); if (file.Length > 48*1024*1024) throw new InvalidDataException("REPLAY.HISTORY.JOB_SIZE");
        var bytes = System.IO.File.ReadAllBytes(path); HarnessCaseReader.RejectDuplicateProperties(bytes);
        var restored = JsonSerializer.Deserialize<PreparedJob>(bytes, new JsonSerializerOptions { UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters=true }) ?? throw new InvalidDataException("REPLAY.HISTORY.JOB_NULL");
        if (restored.Owner != owner || restored.Job.ProviderJobId != id || restored.File.SizeBytes != restored.Bytes.Length
            || Convert.ToHexStringLower(SHA256.HashData(restored.Bytes)) != restored.File.Sha256
            || restored.PreparedAtUtc.Offset != TimeSpan.Zero || restored.PreparedAtUtc > clock.GetUtcNow()
            || restored.File.Schema != restored.Request.Schema || Require(restored.Request, restored.PreparedAtUtc).Input.Source.Sha256 != restored.SourceSha256)
            throw new InvalidDataException("REPLAY.HISTORY.JOB_RESTORE_FENCED");
        var original = Read(restored.Request, restored.PreparedAtUtc);
        var identity = "file-replay:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{restored.SourceSha256}/{restored.Request.RequestHash}/{restored.PreparedAtUtc:O}/{restored.File.Sha256}")));
        if (identity != id || restored.Job.RecordCount != original.LongLength
            || restored.Job != new HistoricalProviderJob(id,HistoricalProviderJobState.Completed,0,original.LongLength,restored.Bytes.Length,100,"")
            || restored.File != new HistoricalProviderFile(restored.File.Sha256,restored.File.Sha256+".replay.json",restored.Request.Schema,restored.Bytes.Length,restored.File.Sha256)
            || !JsonSerializer.SerializeToUtf8Bytes(original).AsSpan().SequenceEqual(restored.Bytes))
            throw new InvalidDataException("REPLAY.HISTORY.JOB_SOURCE_MISMATCH");
        return jobs.GetOrAdd(id, restored);
    }
    public ValueTask<HistoricalProviderJob> GetBatchJobAsync(string id, CancellationToken token)
    { token.ThrowIfCancellationRequested(); return ValueTask.FromResult(Job(id).Job); }
    public ValueTask<IReadOnlyList<HistoricalProviderFile>> ListBatchFilesAsync(string id, CancellationToken token)
    { token.ThrowIfCancellationRequested(); return ValueTask.FromResult<IReadOnlyList<HistoricalProviderFile>>([Job(id).File]); }
    public async ValueTask DownloadBatchFileAsync(string id, HistoricalProviderFile file, string destinationPath, CancellationToken token)
    {
        var prepared = Job(id);
        if (file != prepared.File) throw new InvalidDataException("REPLAY.HISTORY.FILE_IDENTITY_MISMATCH");
        var full = Path.GetFullPath(destinationPath); var relative = Path.GetRelativePath(owner.MutableRoot, full);
        if (!StringComparer.OrdinalIgnoreCase.Equals(owner.ResolveMutableFile(relative), full))
            throw new InvalidDataException("REPLAY.HISTORY.STAGING_ESCAPES_RUN");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await System.IO.File.WriteAllBytesAsync(full, prepared.Bytes, token).ConfigureAwait(false);
    }
    public ValueTask<IHistoricalRecordReader> OpenFileAsync(string path, HistoricalDataSchema schema, int maximum, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var full = Path.GetFullPath(path); _ = owner.ResolveMutableFile(Path.GetRelativePath(owner.MutableRoot, full));
        using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is < 1 or > 32*1024*1024) throw new InvalidDataException("REPLAY.HISTORY.STAGING_SIZE");
        var bytes = new byte[(int)file.Length]; file.ReadExactly(bytes);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var prepared = jobs.Values.Where(job => job.File.Sha256 == hash && job.File.Schema == schema).ToArray();
        if (prepared.Length == 0) throw new InvalidDataException("REPLAY.HISTORY.STAGING_NOT_OWNED");
        return ValueTask.FromResult<IHistoricalRecordReader>(new Reader(JsonSerializer.Deserialize<HistoricalProviderRecord[]>(bytes)!, maximum));
    }
    public ValueTask<IHistoricalRecordReader> OpenRangeAsync(HistoricalProviderRequest request, int maximum, CancellationToken token)
    { token.ThrowIfCancellationRequested(); return ValueTask.FromResult<IHistoricalRecordReader>(new Reader(Read(request), maximum)); }
    sealed class Reader(HistoricalProviderRecord[] rows, int maximum) : IHistoricalRecordReader
    {
        int offset; long sequence; bool disposed;
        public ValueTask<HistoricalProviderRecordBatch?> ReadNextAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); ObjectDisposedException.ThrowIf(disposed, this);
            if (maximum is < 1 or > 65536) throw new ArgumentOutOfRangeException(nameof(maximum));
            if (offset == rows.Length) return ValueTask.FromResult<HistoricalProviderRecordBatch?>(null);
            var next = rows.Skip(offset).Take(maximum).ToArray(); offset += next.Length;
            return ValueTask.FromResult<HistoricalProviderRecordBatch?>(new(next, ++sequence, offset.ToString(System.Globalization.CultureInfo.InvariantCulture), offset == rows.Length));
        }
        public ValueTask DisposeAsync() { disposed = true; return ValueTask.CompletedTask; }
    }
}
