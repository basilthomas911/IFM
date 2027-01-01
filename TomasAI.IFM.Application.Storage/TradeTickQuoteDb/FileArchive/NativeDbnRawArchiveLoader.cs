using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;

namespace TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

/// <summary>Selected file coverage; acquisition verifies its digest before preparation. Bounds are half-open UTC nanoseconds.</summary>
public sealed record RawDbnArchiveFile(string SourceId, string Path, long Bytes, string Dataset,
    ushort Schema, uint InstrumentId, ushort PublisherId, long CoverageStartNs, long CoverageEndNs, string ContractId,
    bool IncludeTrades = true, bool IncludeQuotes = true, bool ContainsOtherInstruments = false,
    long? TickIdBase = null);

/// <summary>Existing native decoder seam, also allowing provider-free fixture qualification.</summary>
public delegate IAsyncEnumerable<ReplayMarketFrame> RawDbnFrameDecoder(Stream input, string dataset,
    uint source, ushort schema, TimeSpan budget, CancellationToken token);

/// <summary>One preparation pass over selected immutable DBN files using the existing decoder, without a replay epoch or database.</summary>
public sealed class NativeDbnRawArchiveLoader : IRawArchiveLoader
{
    readonly RawDbnArchiveFile[] files;
    readonly RawDbnFrameDecoder decode;
    readonly TimeSpan budget;
    readonly int maximumPreparedRecords;

    public NativeDbnRawArchiveLoader(NativeMarketDataRuntime runtime, IEnumerable<RawDbnArchiveFile> files,
        TimeSpan preparationBudget, int maximumPreparedRecords)
        : this(runtime.ReadReplayMbpAsync, files, preparationBudget, maximumPreparedRecords) { }

    public NativeDbnRawArchiveLoader(RawDbnFrameDecoder decoder, IEnumerable<RawDbnArchiveFile> files,
        TimeSpan preparationBudget, int maximumPreparedRecords)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(files);
        if (preparationBudget <= TimeSpan.Zero || preparationBudget > TimeSpan.FromMinutes(30)
            || maximumPreparedRecords <= 0) throw new ArgumentOutOfRangeException(nameof(preparationBudget));
        decode = decoder; this.files = files.ToArray(); budget = preparationBudget;
        this.maximumPreparedRecords = maximumPreparedRecords;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in this.files)
            if (string.IsNullOrWhiteSpace(file.SourceId) || !ids.Add(file.SourceId) || !System.IO.Path.IsPathFullyQualified(file.Path)
                || file.Bytes <= 0 || string.IsNullOrWhiteSpace(file.ContractId) || file.Dataset != "GLBX.MDP3" || file.Schema is not (1 or 2 or 4)
                || file.InstrumentId == 0 || file.PublisherId == 0 || file.CoverageStartNs <= 0
                || file.CoverageStartNs >= file.CoverageEndNs || !file.IncludeTrades && !file.IncludeQuotes
                || file.Schema == 4 && file.IncludeQuotes || file.TickIdBase is < 0)
                throw new ArgumentException("Explicit unique ES source files, schema, mapping and coverage are required.", nameof(files));
    }

    public async Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (string.IsNullOrWhiteSpace(scope.ContractId) || scope.ValueDate == default
            || scope.SessionStartNs <= 0 || scope.SessionStartNs >= scope.SessionEndNs)
            throw new ArgumentException("Explicit ordered contract/value-date scope required.", nameof(scope));
        var selected = files.Where(file => string.Equals(file.ContractId, scope.ContractId, StringComparison.Ordinal)
            && file.CoverageStartNs < scope.SessionEndNs
            && file.CoverageEndNs > scope.SessionStartNs).ToArray();
        bool trades = HasCompleteCoverage(selected.Where(file => file.IncludeTrades), scope);
        bool quotes = HasCompleteCoverage(selected.Where(file => file.IncludeQuotes), scope);
        if (!trades && !quotes) throw new RawArchiveCoverageException("No complete selected trade or quote file coverage for the requested interval.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(budget);
        var cancellation = lifetime.Token;
        List<RawArchiveRecord> records = [];
        for (var index = 0; index < selected.Length; index++)
        {
            var file = selected[index];
            await using var input = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (input.Length != file.Bytes) throw new InvalidDataException("Selected archive length differs from publication receipt.");
            ulong ordinal = 0; long available = 0;
            await foreach (var frame in decode(input, file.Dataset, checked((uint)index + 1), file.Schema, budget, cancellation)
                .WithCancellation(cancellation).ConfigureAwait(false))
            {
                cancellation.ThrowIfCancellationRequested();
                if (frame.Schema != file.Schema || frame.Ordinal <= ordinal || frame.AvailableNs < available || frame.EventNs <= 0 || frame.ReceiveNs <= 0
                    || frame.AvailableNs < Math.Max(frame.EventNs, frame.ReceiveNs))
                    throw new InvalidDataException("Original archive mapping, ordinal or causal availability differs from the selected source.");
                ordinal = frame.Ordinal; available = frame.AvailableNs;
                if (frame.Instrument != file.InstrumentId)
                {
                    if (file.ContainsOtherInstruments) continue;
                    throw new InvalidDataException("An exact-instrument archive contains another instrument.");
                }
                if (frame.Publisher != file.PublisherId)
                    throw new InvalidDataException("Selected instrument publisher differs from the declared source.");
                if (frame.EventNs < Math.Max(scope.SessionStartNs, file.CoverageStartNs)
                    || frame.EventNs >= Math.Min(scope.SessionEndNs, file.CoverageEndNs)) continue;
                BootstrapTradeRow? trade = null; RawArchiveQuote? quote = null;
                if (file.IncludeTrades && (frame.Presence & 2) != 0)
                {
                    if (frame.Action != 'T' || (frame.TradeFlags & 4) != 0 || frame.Price <= 0 || frame.TradeSize == 0)
                        throw new InvalidDataException("Archive contains an invalid original trade.");
                    trade = new(scope.ValueDate, frame.Price / 1_000_000_000m, frame.TradeSize, frame.ProviderSequence,
                        frame.EventNs, frame.ReceiveNs, frame.Action, frame.TradeFlags, frame.Instrument, frame.Publisher);
                }
                if (file.IncludeQuotes && (frame.Presence & 1) != 0)
                    quote = new(frame.EventNs, frame.ReceiveNs, frame.ProviderSequence,
                        frame.Bid / 1_000_000_000m, frame.Ask / 1_000_000_000m, frame.BidSize, frame.AskSize);
                if (trade is null && quote is null) continue;
                if (records.Count >= maximumPreparedRecords)
                    throw new InvalidDataException("Prepared record count exceeds this request's explicit memory-admission limit.");
                // An optional published range maps file ordinals to stable archive tick IDs; provider sequence is never substituted.
                var tickId = trade is not null && file.TickIdBase is { } tickBase ? checked(tickBase + (long)frame.Ordinal) : (long?)null;
                records.Add(new(file.SourceId, frame.Ordinal, frame.AvailableNs, trade, quote, tickId));
            }
            if (input.Length != file.Bytes) throw new InvalidDataException("Selected archive changed during preparation.");
        }
        // Stable merge performed once during preparation, never per strategy decision.
        return new(records.OrderBy(record => record.AvailableNs).ToArray(), scope.SessionStartNs, scope.SessionEndNs, trades, quotes);
    }

    static bool HasCompleteCoverage(IEnumerable<RawDbnArchiveFile> sources, RawArchiveScope scope)
    {
        var until = scope.SessionStartNs; bool gap = false;
        foreach (var file in sources.OrderBy(file => file.CoverageStartNs))
        {
            var from = Math.Max(file.CoverageStartNs, scope.SessionStartNs);
            var end = Math.Min(file.CoverageEndNs, scope.SessionEndNs);
            if (from < until) throw new InvalidDataException("Overlapping sources require a non-overlapping selection for each data type.");
            if (from > until) gap = true;
            until = end;
        }
        return !gap && until == scope.SessionEndNs;
    }
}
