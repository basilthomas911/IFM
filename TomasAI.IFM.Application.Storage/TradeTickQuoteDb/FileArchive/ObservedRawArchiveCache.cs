using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

public sealed record FileArchiveProjectionStatus(long ObservedRecords, int CachedScopes, int TrackedSegments,
    string HistoricalCoverage = "PreparedFilesOnly; live observations do not prove continuous history");

/// <summary>Bounded latest-observed projection. Binary files own durable identity; this cache never advances history coverage.</summary>
internal sealed class ObservedRawArchiveCache(FileArchiveRawStoreOptions options,
    Func<string, DateOnly, RawArchivePreparedData?> historical)
{
    internal sealed record Entry(RawArchiveRecord Row, long ObservationId, int Item, Guid Generation);
    sealed class Scope
    {
        public readonly List<Entry> Trades = [];
        public Entry? Quote;
        public Entry? LatestObservation;
        public bool RequiresFreshQuote;
    }
    sealed class Segment
    {
        public readonly Dictionary<long, (Guid Generation, byte Kind, string Digest)> Recent = [];
        public readonly Queue<long> Order = [];
    }
    readonly object gate = new();
    readonly Dictionary<(string Contract, DateOnly Date), Scope> scopes = [];
    readonly Dictionary<Guid, Segment> segments = [];
    readonly Queue<Guid> segmentOrder = [];
    long observed;
    const int MaximumScopes = 32, MaximumSegments = 128, MaximumTrades = 64, MaximumFingerprints = 64;
    public FileArchiveProjectionStatus Status { get { lock (gate) return new(observed, scopes.Count, segments.Count); } }

    public void Append(RawFuturesStorageBatch batch)
    {
        if (batch.SourceEpoch == Guid.Empty || batch.Records.Length is < 1 or > RawFuturesStorageBatch.MaximumCount)
            throw new InvalidDataException("Invalid raw file batch identity.");
        lock (gate)
        {
            List<(string Contract, DateOnly Date, Entry Entry)> next = [];
            List<(string Contract, DateOnly Date, Entry Entry)> transitions = [];
            List<(RawFuturesStorageRecord Record, string Digest)> fingerprints = [];
            var known = segments.GetValueOrDefault(batch.SourceEpoch);
            long previous = 0;
            foreach (var record in batch.Records)
            {
                if (record.Ordinal <= previous || record.PhysicalGeneration == Guid.Empty || record.Payload.Length is < 1 or > 16_384)
                    throw new InvalidDataException("Invalid raw source ordinal or payload.");
                previous = record.Ordinal;
                var digest = Convert.ToHexString(SHA256.HashData(record.Payload));
                if (known is not null && known.Recent.TryGetValue(record.Ordinal, out var prior))
                {
                    if (prior.Generation != record.PhysicalGeneration || prior.Kind != record.Kind || prior.Digest != digest)
                        throw new InvalidDataException("Retried raw source identity has conflicting bytes.");
                    continue;
                }
                string contract; DateOnly date; uint instrument; ushort publisher; long observationId;
                List<(BootstrapTradeRow? Trade, RawArchiveQuote? Quote)> rows = [];
                if (record.Kind == 1)
                {
                    var e = MessagePackSerializer.Deserialize<FuturesTickTradeDataChangedEvent>(record.Payload);
                    if (e.AssetTypeId != AssetTypeId.Futures || e.OptionMarketPriceObservation is not null || e.Dataset != "GLBX.MDP3")
                        throw new InvalidDataException("The file projection accepts original ES futures observations only.");
                    contract = e.TickDataId.ContractId; date = e.TickDataId.ValueDate; instrument = e.InstrumentId; publisher = e.PublisherId;
                    observationId = e.TickDataId.SequenceId; var t = e.TradeData;
                    if (t.Action != (byte)'T' || t.Price <= 0 || t.Size == 0)
                        throw new InvalidDataException("Invalid original ES trade.");
                    rows.Add((new(date, t.Price, t.Size, t.SourceSequence, t.EventTimestampNanoseconds, t.ReceiveTimestampNanoseconds,
                        checked((short)t.Action), t.DbnFlags, instrument, publisher), null));
                }
                else if (record.Kind == 2)
                {
                    var e = MessagePackSerializer.Deserialize<FuturesTickQuoteDataChangedEvent>(record.Payload);
                    using var quotes = e.QuoteData;
                    if (e.AssetTypeId != AssetTypeId.Futures || e.Dataset != "GLBX.MDP3" || e.QuoteCount == 0 || e.QuoteCount != quotes.Count)
                        throw new InvalidDataException("Invalid original ES quote segment.");
                    contract = e.TickDataId.ContractId; date = e.TickDataId.ValueDate; instrument = e.InstrumentId; publisher = e.PublisherId;
                    observationId = e.TickDataId.SequenceId;
                    foreach (var q in quotes.Items)
                        rows.Add((null, new(q.EventTimestampNanoseconds, q.ReceiveTimestampNanoseconds, q.SourceSequence,
                            q.BidPrice ?? 0, q.AskPrice ?? 0, q.BidSize, q.AskSize, q.BidPrice is null || q.AskPrice is null)));
                }
                else throw new InvalidDataException("Unknown raw source kind.");
                // Live envelopes already crossed the native definition/admission boundary. Archive proofs remain historical-only.
                if (observationId <= 0 || date == default || instrument == 0 || publisher == 0 || contract.Length != 10
                    || !contract.StartsWith("ES", StringComparison.Ordinal)
                    || !DateOnly.TryParseExact(contract.AsSpan(2), "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var expiry))
                    throw new InvalidDataException("The native observation has no canonical ES contract, publisher, instrument or original identity.");
                if (date > expiry)
                    throw new InvalidDataException("The ES observation value date is after its qualified contract expiry.");
                var archive = historical(contract, date);
                for (var item = 0; item < rows.Count; item++)
                {
                    var (trade, quote) = rows[item];
                    var at = trade?.EventNanoseconds ?? quote!.EventNanoseconds;
                    var received = trade?.ReceiveNanoseconds ?? quote!.ReceiveNanoseconds;
                    if (at <= 0 || received <= 0) throw new InvalidDataException("Original event and receive timestamps are required.");
                    var entry = new Entry(new($"raw:{batch.SourceEpoch:N}:{record.PhysicalGeneration:N}",
                        checked((ulong)record.Ordinal * 4097 + (ulong)item + 1), Math.Max(at, received), trade, quote,
                        trade is null ? null : observationId), observationId, item, record.PhysicalGeneration);
                    transitions.Add((contract, date, entry));
                    // One authoritative input per covered interval; live delivery cannot duplicate a pinned archive tape.
                    if (archive is not null && at >= archive.CoverageStartNs && at < archive.CoverageEndNs
                        && (trade is not null ? archive.HasTradeCoverage : archive.HasQuoteCoverage)) continue;
                    next.Add((contract, date, entry));
                }
                fingerprints.Add((record, digest));
            }
            var stagedIds = new Dictionary<(string, DateOnly, long), BootstrapTradeRow>();
            foreach (var value in next.Where(v => v.Entry.Row.Trade is not null))
            {
                var identity = (value.Contract, value.Date, value.Entry.ObservationId);
                var cached = scopes.GetValueOrDefault((value.Contract, value.Date))?.Trades.FirstOrDefault(e => e.ObservationId == value.Entry.ObservationId)?.Row.Trade;
                if (cached is not null && cached != value.Entry.Row.Trade
                    || stagedIds.TryGetValue(identity, out var staged) && staged != value.Entry.Row.Trade)
                    throw new InvalidDataException("Original ES tick identity has conflicting observations.");
                stagedIds[identity] = value.Entry.Row.Trade!;
            }
            // Decode and validate the whole batch before mutating any published cache state.
            if (known is null)
            {
                while (segments.Count >= MaximumSegments) segments.Remove(segmentOrder.Dequeue());
                known = new(); segments.Add(batch.SourceEpoch, known); segmentOrder.Enqueue(batch.SourceEpoch);
            }
            foreach (var (record, digest) in fingerprints)
            {
                while (known.Recent.Count >= MaximumFingerprints) known.Recent.Remove(known.Order.Dequeue());
                known.Recent[record.Ordinal] = (record.PhysicalGeneration, record.Kind, digest); known.Order.Enqueue(record.Ordinal);
            }
            foreach (var value in transitions)
            {
                var key = (value.Contract, value.Date);
                if (!scopes.TryGetValue(key, out var scope))
                {
                    if (scopes.Count >= MaximumScopes)
                    {
                        var oldest = scopes.Keys.OrderBy(k => k.Date).ThenBy(k => k.Contract, StringComparer.Ordinal).First();
                        if (value.Date < oldest.Date) continue; // Retained on disk; an old replay does not evict current observations.
                        scopes.Remove(oldest);
                    }
                    scopes.Add(key, scope = new());
                }
                var latest = scope.LatestObservation;
                if (latest is null || CompareAvailability(value.Entry, latest) > 0)
                {
                    if (latest is not null && latest.Generation != value.Entry.Generation)
                    { scope.Quote = null; scope.RequiresFreshQuote = true; }
                    scope.LatestObservation = value.Entry;
                }
            }
            var changed = new HashSet<Scope>();
            foreach (var value in next)
            {
                if (!scopes.TryGetValue((value.Contract, value.Date), out var scope)) continue;
                if (value.Entry.Row.Trade is not null)
                {
                    var existing = scope.Trades.FindIndex(e => e.ObservationId == value.Entry.ObservationId);
                    if (existing >= 0) scope.Trades.RemoveAt(existing);
                    scope.Trades.Add(value.Entry); changed.Add(scope);
                }
                else if (scope.LatestObservation?.Generation == value.Entry.Generation
                    && (scope.Quote is null || Compare(value.Entry, scope.Quote) >= 0))
                { scope.Quote = value.Entry; scope.RequiresFreshQuote = false; }
            }
            foreach (var scope in changed)
            {
                scope.Trades.Sort((a, b) => Compare(b, a));
                if (scope.Trades.Count > MaximumTrades) scope.Trades.RemoveRange(MaximumTrades, scope.Trades.Count - MaximumTrades);
            }
            observed = checked(observed + fingerprints.Count);
        }
    }

    public Entry[] Trades(string contract, DateOnly date, long cutoff)
    { lock (gate) return scopes.TryGetValue((contract, date), out var scope)
        ? scope.Trades.Where(e => e.Row.AvailableNs <= cutoff && e.Row.Trade!.EventNanoseconds <= cutoff).ToArray() : []; }
    public bool HasContract(string contract)
    { lock (gate) return scopes.Keys.Any(key => key.Contract == contract); }
    public RawArchiveQuoteResult Quote(string contract, DateOnly date, long cutoff, long maximumAge)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumAge);
        lock (gate)
        {
            var scope = scopes.GetValueOrDefault((contract, date));
            var entry = scope?.Quote;
            if (entry is null && scope?.RequiresFreshQuote == true && scope.LatestObservation!.Row.AvailableNs <= cutoff)
                return new(RawArchiveQuoteStatus.Reset, null);
            if (entry is null || entry.Row.AvailableNs > cutoff || entry.Row.Quote!.EventNanoseconds > cutoff) return new(RawArchiveQuoteStatus.Missing, null);
            var q = entry.Row.Quote;
            if (q.IsReset) return new(RawArchiveQuoteStatus.Reset, q);
            if (q.BidPrice <= 0 || q.AskPrice < q.BidPrice || q.BidSize <= 0 || q.AskSize <= 0) return new(RawArchiveQuoteStatus.Invalid, q);
            return new(cutoff - q.EventNanoseconds > maximumAge ? RawArchiveQuoteStatus.Stale : RawArchiveQuoteStatus.Usable, q);
        }
    }
    internal static int Compare(Entry a, Entry b)
    {
        var eventA = a.Row.Trade?.EventNanoseconds ?? a.Row.Quote!.EventNanoseconds;
        var eventB = b.Row.Trade?.EventNanoseconds ?? b.Row.Quote!.EventNanoseconds;
        var order = eventA.CompareTo(eventB); if (order != 0) return order;
        order = a.Row.AvailableNs.CompareTo(b.Row.AvailableNs); if (order != 0) return order;
        order = a.ObservationId.CompareTo(b.ObservationId); return order != 0 ? order : a.Item.CompareTo(b.Item);
    }
    static int CompareAvailability(Entry a, Entry b)
    {
        var order = a.Row.AvailableNs.CompareTo(b.Row.AvailableNs); if (order != 0) return order;
        order = a.ObservationId.CompareTo(b.ObservationId); return order != 0 ? order : a.Item.CompareTo(b.Item);
    }
    internal static FuturesTickDataV2ReadModel Tick(string contract, DateOnly date, Entry value)
    {
        var trade = value.Row.Trade!;
        return new(contract, date, value.ObservationId,
            TimeOnly.FromDateTime(DateTimeOffset.UnixEpoch.AddTicks(trade.EventNanoseconds / 100).UtcDateTime), trade.Price, checked((int)trade.Size));
    }
}
