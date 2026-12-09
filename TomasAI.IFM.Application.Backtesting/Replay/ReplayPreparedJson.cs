using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Bounded transport for hash-verified, offline SDK preparation rows.
/// Caller owns the original verified handle; enumeration never reopens a path.</summary>
internal static class ReplayPreparedJson
{
    internal sealed record SourceRow(ulong Ordinal, string Json);
    sealed record Envelope(int Version, string Dataset, string SourceSha256, ulong Ordinal, string Json);
    const int MaximumLineBytes = 512 * 1024;
    static readonly UTF8Encoding Utf8 = new(false, true);

    internal static async IAsyncEnumerable<SourceRow> ReadAsync(Stream input, string dataset,
        string sourceHash, int maximumRows, [EnumeratorCancellation] CancellationToken cancellation)
    {
        ulong ordinal = 0; int count = 0;
        await foreach (var line in Lines(input, cancellation).ConfigureAwait(false))
        {
            if (++count > maximumRows) throw new InvalidDataException("REPLAY.PREPARED_ROW_CAPACITY");
            var row = JsonSerializer.Deserialize<Envelope>(line) ?? throw new InvalidDataException("REPLAY.PREPARED_ROW_MISSING");
            if (row.Version != 1 || row.Dataset != dataset || row.SourceSha256 != sourceHash
                || row.Ordinal <= ordinal || string.IsNullOrEmpty(row.Json) || Utf8.GetByteCount(row.Json) > 65_536)
                throw new InvalidDataException("REPLAY.PREPARED_SOURCE_IDENTITY_CHANGED");
            ordinal = row.Ordinal; yield return new(row.Ordinal, row.Json);
        }
    }
    static async IAsyncEnumerable<string> Lines(Stream source,
        [EnumeratorCancellation] CancellationToken cancellation)
    {
        var block = ArrayPool<byte>.Shared.Rent(65_536);
        var line = ArrayPool<byte>.Shared.Rent(MaximumLineBytes);
        int retained = 0;
        try
        {
            int count;
            while ((count = await source.ReadAsync(block.AsMemory(0, 65_536), cancellation).ConfigureAwait(false)) != 0)
                for (int i = 0; i < count; i++)
                {
                    if (block[i] == '\n')
                    {
                        if (retained == 0) throw new InvalidDataException("REPLAY.PREPARED_EMPTY_LINE");
                        yield return Utf8.GetString(line, 0, retained); retained = 0;
                    }
                    else
                    {
                        if (retained == MaximumLineBytes) throw new InvalidDataException("REPLAY.PREPARED_LINE_CAPACITY");
                        line[retained++] = block[i];
                    }
                }
            if (retained != 0) throw new InvalidDataException("REPLAY.PREPARED_TRUNCATED_LINE");
        }
        finally { ArrayPool<byte>.Shared.Return(block, true); ArrayPool<byte>.Shared.Return(line, true); }
    }
}
