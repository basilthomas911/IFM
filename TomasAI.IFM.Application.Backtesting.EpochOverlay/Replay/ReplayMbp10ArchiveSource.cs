using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public sealed record ReplayMbp10Archive(string SourceId, uint NativeSource, string Path, long Bytes,
    string Sha256, DateTimeOffset CoverageStartUtc, DateTimeOffset CoverageExclusiveEndUtc);

/// <summary>Bounded short-interval file source for the early historical proof.
/// Hash verification and decoding share each immutable handle. Large runs must
/// import/page run-owned data rather than opening an unbounded file merge or
/// retaining a decoder across an arbitrarily long business-processing run.</summary>
public sealed class ReplayMbp10ArchiveSource : IReplayMarketInputSource
{
    readonly IReplayMarketArchiveDecoder decoder;
    readonly ReplayMbp10Archive[] archives;
    readonly string dataset;
    readonly uint instrument;
    readonly ushort publisher;
    public IReadOnlyDictionary<string, uint> SourceBindings { get; }

    public ReplayMbp10ArchiveSource(NativeMarketDataRuntime decoder, string dataset, uint instrument,
        ushort publisher, IReadOnlyList<ReplayMbp10Archive> archives)
        : this(new NativeReplayArchiveDecoder(decoder), dataset, instrument, publisher, archives) { }

    public ReplayMbp10ArchiveSource(IReplayMarketArchiveDecoder decoder, string dataset, uint instrument,
        ushort publisher, IReadOnlyList<ReplayMbp10Archive> archives)
    {
        this.decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
        ArgumentNullException.ThrowIfNull(archives);
        if (dataset is not ("GLBX.MDP3" or "XCBF.PITCH") || instrument == 0 || publisher == 0 || archives.Count is < 1 or > 4
            || archives.Any(a => a is null || string.IsNullOrWhiteSpace(a.SourceId) || a.NativeSource == 0
                || a.CoverageStartUtc.Offset != TimeSpan.Zero || a.CoverageExclusiveEndUtc.Offset != TimeSpan.Zero
                || a.CoverageStartUtc >= a.CoverageExclusiveEndUtc))
            throw new ArgumentException("Bounded, frozen ES MBP-10 source identities and coverage are required.");
        this.archives = archives.OrderBy(a => a.CoverageStartUtc).ToArray();
        if (this.archives.Zip(this.archives.Skip(1)).Any(p => p.First.CoverageExclusiveEndUtc != p.Second.CoverageStartUtc)
            || this.archives.Select(a => a.NativeSource).Distinct().Count() != archives.Count)
            throw new ArgumentException("Source coverage must be contiguous with unique native identities.", nameof(archives));
        SourceBindings = this.archives.ToFrozenDictionary(a => a.SourceId, a => a.NativeSource, StringComparer.Ordinal);
        (this.dataset, this.instrument, this.publisher) = (dataset, instrument, publisher);
    }

    public IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> ReadRange(DateTimeOffset fromInclusive,
        DateTimeOffset toExclusive, TimeSpan originalPhysicalBudget)
    {
        if (fromInclusive.Offset != TimeSpan.Zero || toExclusive.Offset != TimeSpan.Zero || fromInclusive >= toExclusive
            || fromInclusive < archives[0].CoverageStartUtc || toExclusive > archives[^1].CoverageExclusiveEndUtc
            || originalPhysicalBudget <= TimeSpan.Zero || originalPhysicalBudget > TimeSpan.FromMinutes(30))
            throw new ArgumentException("The requested UTC range must be covered by the frozen source interval and physical budget.");
        var from = checked((fromInclusive.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
        var to = checked((toExclusive.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
        var streams = archives.Where(a => a.CoverageStartUtc < toExclusive && a.CoverageExclusiveEndUtc > fromInclusive)
            .ToDictionary(a => a.SourceId, a => Read(a, from, to, originalPhysicalBudget), StringComparer.Ordinal);
        return ReplayInputMerge.MergeAsync(streams, 4);
    }
    async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Read(ReplayMbp10Archive archive, long from, long to,
        TimeSpan physicalBudget, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        await using var verified = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, cancellation).ConfigureAwait(false);
        ReplayOrderingInputScope.Current?.ObserveVerifiedCoverage(archive.SourceId,from,to,archive.Sha256);
        var rows = decoder is IReplayRangeArchiveDecoder { SupportsArchiveWindow: true } ranged
            ? ranged.ReadReplayMbp10RangeAsync(verified.Input, archive.Path, archive.Bytes, archive.Sha256, dataset,
                archive.NativeSource, new(from, to, instrument, publisher), physicalBudget, cancellation)
            : decoder.ReadReplayMbp10Async(verified.Input, archive.Path, archive.Bytes, archive.Sha256,
                dataset, archive.NativeSource, physicalBudget, cancellation);
        await foreach (var raw in rows.ConfigureAwait(false))
        {
            if (raw.Instrument != instrument || raw.Publisher != publisher || raw.Schema != 2 || raw.Ordinal > long.MaxValue)
                throw new InvalidDataException("REPLAY.ARCHIVE_SOURCE_MAPPING_CHANGED");
            if (raw.AvailableNs < from) continue;
            if (raw.AvailableNs >= to) yield break;
            yield return new ReplayScheduledInput<ReplayMarketFrame>(raw.AvailableNs, raw.EventNs, raw.ReceiveNs, archive.SourceId, (long)raw.Ordinal,
                ReplayInputPriority.MarketData, raw){Ordering=ReplayOrderingInputScope.Current?.BindMarketInput(archive.SourceId,raw.AvailableNs,raw.ProviderSequence,(long)raw.Ordinal)};
        }
    }
}
