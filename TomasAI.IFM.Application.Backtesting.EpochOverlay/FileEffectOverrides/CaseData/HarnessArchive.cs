using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessObservation<T>(string Contract, string Frame, long Sequence,
    DateTimeOffset SourceUtc, DateTimeOffset AvailableAtUtc, int SchemaVersion, string ProducerVersion, T Value);

/// <summary>Authenticated immutable source records, exposed only at their availability cut.</summary>
public sealed class HarnessArchive<T>
{
    readonly HarnessObservation<T>[] records;
    readonly HarnessSource source;
    public HarnessSource Source => source with { Contracts = (string[])source.Contracts.Clone() };
    HarnessArchive(HarnessSource source, HarnessObservation<T>[] records)
        => (this.source, this.records) = (source with { Contracts = (string[])source.Contracts.Clone() }, records);

    public static HarnessArchive<T> Open(string packageRoot, HarnessSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var root = Path.GetFullPath(packageRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, source.RelativePath));
        if (!Path.IsPathFullyQualified(packageRoot) || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            || !HarnessCaseReader.LocalPath(source.RelativePath) || source.Bytes is <= 0 or > 32 * 1024 * 1024
            || !HarnessCaseReader.Hash(source.Sha256) || source.Contracts is null
            || string.IsNullOrWhiteSpace(source.ProducerVersion)) throw new InvalidDataException("HARNESS.ARCHIVE.DESCRIPTOR_INVALID");
        for (var current = new FileInfo(path).Directory; current is not null; current = current.Parent)
        {
            if (current.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("HARNESS.ARCHIVE.LINK_FORBIDDEN");
            if (current.FullName.TrimEnd(Path.DirectorySeparatorChar).Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) break;
        }
        var file = new FileInfo(path);
        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length != source.Bytes)
            throw new InvalidDataException("HARNESS.ARCHIVE.FILE_IDENTITY");
        using var stream = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytes = new byte[checked((int)source.Bytes)]; stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || Convert.ToHexStringLower(SHA256.HashData(bytes)) != source.Sha256)
            throw new InvalidDataException("HARNESS.ARCHIVE.HASH_MISMATCH");
        HarnessCaseReader.RejectDuplicateProperties(bytes);
        var options = new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true, MaxDepth = 64 };
        var records = JsonSerializer.Deserialize<HarnessObservation<T>[]>(bytes, options)
            ?? throw new InvalidDataException("HARNESS.ARCHIVE.NULL");
        var previous = new Dictionary<string, (long Sequence, DateTimeOffset At)>(StringComparer.Ordinal);
        foreach (var row in records)
        {
            if (row is null || row.Value is null || row.Sequence <= 0 || row.SchemaVersion <= 0
                || !source.Contracts.Contains(row.Contract, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(row.Frame)
                || row.SourceUtc.Offset != TimeSpan.Zero || row.AvailableAtUtc.Offset != TimeSpan.Zero
                || row.SourceUtc < source.CoverageStartUtc || row.SourceUtc >= source.CoverageExclusiveEndUtc
                || row.AvailableAtUtc < row.SourceUtc || row.ProducerVersion != source.ProducerVersion
                || previous.TryGetValue(row.Contract + "/" + row.Frame, out var old)
                    && (row.Sequence <= old.Sequence || row.AvailableAtUtc < old.At))
                throw new InvalidDataException("HARNESS.ARCHIVE.CAUSAL_IDENTITY");
            previous[row.Contract + "/" + row.Frame] = (row.Sequence, row.AvailableAtUtc);
        }
        return new(source, records);
    }

    public HarnessObservation<T>[] Read(string contract, string frame, DateTimeOffset cut, int count)
    {
        if (count is < 1 or > 4096 || cut.Offset != TimeSpan.Zero || cut < source.AvailableAtUtc
            || !source.Contracts.Contains(contract, StringComparer.Ordinal)) throw new InvalidDataException("HARNESS.ARCHIVE.READ_SCOPE");
        var selected = records.Where(row => row.Contract == contract && row.Frame == frame && row.AvailableAtUtc <= cut)
            .TakeLast(count).ToArray();
        // T may contain arrays or mutable DTOs. Observation records themselves being immutable is insufficient.
        return JsonSerializer.Deserialize<HarnessObservation<T>[]>(JsonSerializer.SerializeToUtf8Bytes(selected))!;
    }

    public HarnessObservation<T>[] ReadAvailable(DateTimeOffset cut)
    {
        if (cut.Offset != TimeSpan.Zero || cut < source.AvailableAtUtc) throw new InvalidDataException("HARNESS.ARCHIVE.READ_SCOPE");
        var selected = records.Where(row => row.AvailableAtUtc <= cut).ToArray();
        return JsonSerializer.Deserialize<HarnessObservation<T>[]>(JsonSerializer.SerializeToUtf8Bytes(selected))!;
    }
}
