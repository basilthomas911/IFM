using System.Buffers.Binary;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.FuturesVwapSignal;
using TomasAI.IFM.Shared.MarketData.Contracts.LastPrice;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public sealed record ReplayContractBinding(string ContractId, uint Instrument, ushort Publisher, MarketDataLane Lane);
public sealed record ReplayNativeReadValue(ReplayContractBinding Contract,LivePublication Publication,long Revision);
public sealed record ReplayNativeReadCut(DateOnly ValueDate,DateTimeOffset AtUtc,long Revision,ReplayNativeReadValue[] Values);

/// <summary>Run-local query view of the exact frozen native publications. It
/// calculates no prices, bars or indicators and acquires no subscriptions.
/// Install before the application sink so handlers observe their own frame.</summary>
public sealed class ReplayMarketState : IReplayPublicationSink, IDisposable
{
    readonly object sync = new();
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly IReplayPublicationSink next;
    readonly Dictionary<string, ReplayContractBinding> contracts;
    readonly Dictionary<(MarketDataLane Lane, uint Instrument, ushort Publisher), ReplayContractBinding> instruments;
    readonly Dictionary<string, LivePublication> current = new(StringComparer.Ordinal);
    readonly Dictionary<string,long> revisions=new(StringComparer.Ordinal);
    long revision;
    readonly ulong generationLow, generationHigh;
    readonly DateOnly valueDate;
    bool retired;
    bool initialHistorySealed;

    public ReplayMarketState(ReplayTimeProvider clock, ReplayCausalBarrier barrier, DateOnly valueDate,
        IReadOnlyList<ReplayContractBinding> contracts, IReplayPublicationSink next)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        this.next = next ?? throw new ArgumentNullException(nameof(next));
        ArgumentNullException.ThrowIfNull(contracts);
        if (clock.Identity != barrier.Identity || valueDate == default) throw new InvalidOperationException("REPLAY.GENERATION_FENCED");
        if (contracts.Count is < 1 or > 4160 || contracts.Any(value => value is null ||
            string.IsNullOrWhiteSpace(value.ContractId) || value.ContractId.Length > 128 || value.Instrument == 0 || value.Publisher == 0 ||
            value.Lane is not (MarketDataLane.FuturesGlbx or MarketDataLane.FuturesXcbf)))
            throw new ArgumentException("Frozen futures contract bindings are required.", nameof(contracts));
        this.contracts = contracts.ToDictionary(value => value.ContractId, StringComparer.Ordinal);
        instruments = contracts.ToDictionary(value => (value.Lane, value.Instrument, value.Publisher));
        this.valueDate = valueDate;
        Span<byte> identity = stackalloc byte[16]; clock.WorkerGenerationId.TryWriteBytes(identity);
        generationLow = BinaryPrimitives.ReadUInt64LittleEndian(identity);
        generationHigh = BinaryPrimitives.ReadUInt64LittleEndian(identity[8..]);
    }

    public async ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
        ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        physicalCancellation.ThrowIfCancellationRequested(); frame.RequireOwner(barrier);
        if (clock.ReplayFrameId != frame.FrameId) throw new InvalidDataException("REPLAY.PUBLICATION_FRAME_MISMATCH");
        Store(publication, generation, initialHistory: false);
        await next.DispatchAsync(publication, generation, frame, physicalCancellation).ConfigureAwait(false);
    }

    internal ReplayContractBinding RequireInitialHistoryOwner(ReplayTimeProvider expectedClock)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (!ReferenceEquals(clock, expectedClock) || initialHistorySealed || current.Count != 0
                || contracts.Count != 1 || contracts.Values.Single().ContractId is not { Length: 10 } id
                || !id.StartsWith("ES", StringComparison.Ordinal) || barrier.OutstandingCount != 0
                || clock.NextTimerUtc is not null || clock.ReplayFrameId is not null)
                throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_OWNER_OR_PHASE_MISMATCH");
            return contracts.Values.Single();
        }
    }

    internal IReadOnlyList<ReplayContractBinding> RequireInitialHistoryOwners(ReplayTimeProvider expectedClock)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (!ReferenceEquals(clock, expectedClock) || initialHistorySealed || current.Count != 0 || barrier.OutstandingCount != 0
                || clock.NextTimerUtc is not null || clock.ReplayFrameId is not null)
                throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_OWNER_OR_PHASE_MISMATCH");
            return contracts.Values.ToArray();
        }
    }

    internal void PrimeInitialHistory(LivePublication publication, ReplayGeneration generation)
        => Store(publication, generation, initialHistory: true);
    internal void SealInitialHistory()
    {
        lock (sync)
        {
            if (retired || initialHistorySealed || current.Count != contracts.Count)
                throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_INCOMPLETE");
            initialHistorySealed = true;
        }
    }

    void Store(LivePublication publication, ReplayGeneration generation, bool initialHistory)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (initialHistory && (initialHistorySealed || clock.ReplayFrameId is not null || barrier.OutstandingCount != 0))
                throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_PHASE_CLOSED");
            if (!initialHistory) initialHistorySealed = true;
            if (generation != clock.Identity || publication.Size != 656 ||
                publication.Reserved != 0 || publication.Flags > 31 || publication.Update > 3 || publication.Source.Size != 128 ||
                publication.Source.Kind is not (1 or 2) || publication.Source.GenerationLow != generationLow ||
                publication.Source.GenerationHigh != generationHigh)
                throw new InvalidDataException("REPLAY.PUBLICATION_IDENTITY_MISMATCH");
            // Decode with the existing native mapping; never reconstruct a book
            // from a later cache or turn an undefined quote into its prior value.
            if (!publication.TryGetMarketPrice("", AssetTypeId.Futures, out var decoded) ||
                !instruments.TryGetValue((publication.Source.Lane, publication.Source.Instrument, decoded.PublisherId), out var binding) ||
                decoded.ValueDate != valueDate || publication.ObservedAtUtc > clock.GetUtcNow() ||
                decoded.Quote is { } quote && (quote.EventTimestamp > clock.GetUtcNow() || quote.ReceiveTimestamp > clock.GetUtcNow()) ||
                decoded.Trade is { } trade && (trade.EventTimestamp > clock.GetUtcNow() || trade.ReceiveTimestamp > clock.GetUtcNow()))
                throw new InvalidDataException("REPLAY.PUBLICATION_SOURCE_OR_TIME_MISMATCH");
            current[binding.ContractId] = publication;
            revisions[binding.ContractId]=checked(++revision);
        }
    }

    internal void RequireBinding(ReplayTimeProvider expectedClock, DateOnly expectedDate)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (!ReferenceEquals(clock, expectedClock) || valueDate != expectedDate)
                throw new InvalidOperationException("REPLAY.MARKET_VIEW_OWNER_MISMATCH");
        }
    }

    public bool TryGetMarketPrice(string contractId, out FuturesMarketPriceSnapshot snapshot)
    {
        lock (sync)
        {
            if (!retired && current.TryGetValue(contractId, out var value))
                return value.TryGetMarketPrice(contractId, AssetTypeId.Futures, out snapshot);
            snapshot = default; return false;
        }
    }
    /// <summary>Copies native state and its read-model revision atomically. Reading never advances the revision or emits events.</summary>
    public ReplayNativeReadCut CaptureReadCut()
    {
        lock(sync)
        {
            ObjectDisposedException.ThrowIf(retired,this);
            return new(valueDate,clock.GetUtcNow(),revision,current.OrderBy(pair=>revisions[pair.Key])
                .Select(pair=>new ReplayNativeReadValue(contracts[pair.Key],pair.Value,revisions[pair.Key])).ToArray());
        }
    }
    public bool TryGetSessionStatistics(string contractId, out FuturesSessionStatisticsSnapshot snapshot)
    {
        lock (sync)
        {
            if (!retired && current.TryGetValue(contractId, out var value)) return value.TryGetSessionStatistics(contractId, out snapshot);
            snapshot = default; return false;
        }
    }
    public bool TryGetVwap(string contractId, out FuturesVwapSourceCheckpoint? checkpoint)
    {
        lock (sync)
        {
            if (!retired && current.TryGetValue(contractId, out var value)) return value.TryGetVwap(out checkpoint);
            checkpoint = null; return false;
        }
    }
    public IFuturesLastPriceReader GetFuturesReader(string contractId)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (!contracts.ContainsKey(contractId)) throw new InvalidOperationException("REPLAY.CONTRACT_NOT_IN_MANIFEST");
            return new Reader(this, contractId, valueDate);
        }
    }
    sealed class Reader(ReplayMarketState owner, string contract, DateOnly date) : IFuturesLastPriceReader
    {
        public string FuturesContractId => contract;
        public DateOnly ValueDate => date;
        public bool TryGetLastTrade(out LastTradeTickSnapshot snapshot)
        {
            if (owner.TryGetMarketPrice(contract, out var market) && market.Trade is { } trade)
            { snapshot = new(contract, date, trade.LastPrice, trade.LastSize, trade.SourceSequence, trade.EventTimestamp, trade.ReceiveTimestamp); return true; }
            snapshot = default; return false;
        }
        public bool TryGetLastQuote(out LastQuoteTickSnapshot snapshot)
        {
            lock (owner.sync)
            {
                if (!owner.retired && owner.current.TryGetValue(contract, out var value)) return value.TryGetLastQuote(contract, date, out snapshot);
                snapshot = default; return false;
            }
        }
    }
    public void Dispose() { lock (sync) { retired = true; current.Clear(); } }
}
