using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Nonserializable, single-use proof binding a quiet native warmup to
/// its exact clock, view, source map and next native application sequence.</summary>
public sealed class ReplayInitialHistoryReceipt
{
    readonly IReplayMarketEpoch native;
    readonly ReplayTimeProvider clock;
    readonly ReplayMarketState market;
    readonly IReadOnlyDictionary<string, uint> sources;
    readonly LivePublication[] publications;
    int consumed;
    public ulong NativeInputs { get; }
    readonly DateTimeOffset? nativeHistoryFrom;
    public DateTimeOffset ReadyAtUtc { get; }
    public int InitialPublicationCount => publications.Length;
    /// <summary>Seed calculation cutoff preceding the genuine initialization
    /// trade. The tick must never observe a seed computed from its own interval.</summary>
    public DateTimeOffset InitializationSeedCutoffUtc { get; }
    public IReadOnlyDictionary<string, DateTimeOffset> InitializationSeedCutoffs { get; }
    internal ReplayInitialHistoryReceipt(IReplayMarketEpoch native, ReplayTimeProvider clock, ReplayMarketState market,
        IReadOnlyDictionary<string, uint> sources, ulong inputs, DateTimeOffset readyAtUtc, LivePublication[] publications,
        DateTimeOffset seedCutoffUtc, IReadOnlyDictionary<string, DateTimeOffset>? seedCutoffs = null, DateTimeOffset? nativeHistoryFromUtc = null)
    {
        (this.native, this.clock, this.market, this.sources, NativeInputs, ReadyAtUtc, this.publications)
            = (native, clock, market, sources, inputs, readyAtUtc, publications);
        nativeHistoryFrom=nativeHistoryFromUtc;
        InitializationSeedCutoffUtc = seedCutoffUtc;
        InitializationSeedCutoffs = new System.Collections.ObjectModel.ReadOnlyDictionary<string, DateTimeOffset>(
            seedCutoffs is null ? new Dictionary<string, DateTimeOffset>() : new Dictionary<string, DateTimeOffset>(seedCutoffs, StringComparer.Ordinal));
    }
    internal (DateTimeOffset From,DateTimeOffset Until) RequireRawReadPrefix(ReplayTimeProvider candidate, IReadOnlyDictionary<string,uint> bindings)
    {
        if(nativeHistoryFrom is not{} from||!ReferenceEquals(clock,candidate)||NativeInputs==0||candidate.GetUtcNow()<ReadyAtUtc
            ||!sources.OrderBy(pair=>pair.Key).SequenceEqual(bindings.OrderBy(pair=>pair.Key)))
            throw new InvalidOperationException("REPLAY.RAW_READ.PRIMED_OWNER_MISMATCH");
        return (from,ReadyAtUtc);
    }
    internal IReadOnlyList<LivePublication> InitializationView(IReplayMarketEpoch expectedNative, ReplayTimeProvider expectedClock)
    {
        if (!ReferenceEquals(native, expectedNative) || !ReferenceEquals(clock, expectedClock)
            || clock.GetUtcNow() != ReadyAtUtc || Volatile.Read(ref consumed) != 0
            || !publications.Any(value => value.Update == 3))
            throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_INITIALIZATION_VIEW_UNAVAILABLE");
        return publications;
    }
    internal ulong Consume(IReplayMarketEpoch expectedNative, ReplayTimeProvider expectedClock,
        IReplayPublicationSink expectedSink, IReadOnlyDictionary<string, uint> expectedSources)
    {
        if (!ReferenceEquals(native, expectedNative) || !ReferenceEquals(clock, expectedClock)
            || !ReferenceEquals(market, expectedSink) || clock.GetUtcNow() != ReadyAtUtc
            || sources.Count != expectedSources.Count || sources.Any(p => !expectedSources.TryGetValue(p.Key, out var id) || id != p.Value))
            throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_HANDOFF_OWNER_MISMATCH");
        if (Interlocked.Exchange(ref consumed, 1) != 0) throw new InvalidOperationException("REPLAY.INITIAL_HISTORY_HANDOFF_ALREADY_USED");
        return NativeInputs;
    }
}

/// <summary>Initial ES book/session priming before actor business startup. Only
/// the last genuine trade and its following records become a private read view; no
/// application sink, broker or actor transport is invoked. Indicator preparation
/// and full causal readiness remain separate bootstrap requirements.</summary>
public static class ReplayInitialHistoryPrimer
{
    public static async Task<ReplayInitialHistoryReceipt> PrimeAsync(IReplayMarketEpoch native,
        ReplayTimeProvider clock, ReplayCausalBarrier barrier, ReplayMarketState market,
        IReadOnlyDictionary<string, uint> sourceBindings,
        IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> orderedHistory,
        DateTimeOffset businessStartUtc, TimeSpan physicalBudget, CancellationToken physicalCancellation,
        DateTimeOffset? initializationPublicationStartUtc = null)
    {
        ArgumentNullException.ThrowIfNull(native); ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(barrier); ArgumentNullException.ThrowIfNull(market);
        ArgumentNullException.ThrowIfNull(sourceBindings); ArgumentNullException.ThrowIfNull(orderedHistory);
        if (clock.Identity != barrier.Identity || native.Generation != clock.WorkerGenerationId
            || businessStartUtc.Offset != TimeSpan.Zero || businessStartUtc <= clock.GetUtcNow()
            || physicalBudget <= TimeSpan.Zero || physicalBudget > TimeSpan.FromMinutes(30))
            throw new ArgumentException("Bound native/clock owners, a future UTC start and a bounded physical budget are required.");
        if (initializationPublicationStartUtc is { } start && (start.Offset != TimeSpan.Zero
            || start < clock.GetUtcNow() || start >= businessStartUtc || businessStartUtc - start > TimeSpan.FromSeconds(2)))
            throw new ArgumentException("The initialization suffix must be an explicit bounded UTC interval before business replay.", nameof(initializationPublicationStartUtc));
        var binding = market.RequireInitialHistoryOwner(clock);
        if (sourceBindings.Count is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(sourceBindings));
        var sources = sourceBindings.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (sources.Count is < 1 or > 128 || sources.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == 0)
            || sources.Values.Distinct().Count() != sources.Count)
            throw new ArgumentException("Unique frozen source bindings are required.", nameof(sourceBindings));
        using var deadline = new CancellationTokenSource(physicalBudget, TimeProvider.System);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, deadline.Token);
        var token = lifetime.Token;
        var input = orderedHistory.GetAsyncEnumerator(token);
        Task<bool>? move = null;
        Exception? failure = null;
        ulong admitted = 0;
        var ordinals = new Dictionary<uint, ulong>();
        long previousAvailability = 0;
        var held = new List<ReplayMarketFrame>();
        var heldTrade = false;
        List<LivePublication> publications = [];
        try
        {
            while (true)
            {
                move = input.MoveNextAsync().AsTask();
                if (!await move.WaitAsync(token).ConfigureAwait(false)) break;
                move = null; token.ThrowIfCancellationRequested();
                var next = input.Current; var raw = next.Payload;
                if (next.Priority != ReplayInputPriority.MarketData || next.SourceOrdinal <= 0 || raw.Sequence != 0 || raw.Warmup != 0
                    || !sources.TryGetValue(next.SourceId, out var source) || source != raw.Source
                    || (ulong)next.SourceOrdinal != raw.Ordinal || raw.Ordinal <= ordinals.GetValueOrDefault(raw.Source)
                    || next.AvailabilityNs != raw.AvailableNs || next.EventNs != raw.EventNs || next.ReceiveNs != raw.ReceiveNs
                    || raw.AvailableNs < previousAvailability || raw.Instrument != binding.Instrument || raw.Publisher != binding.Publisher
                    || ReplayInputMerge.ClockInstant(raw.AvailableNs) >= businessStartUtc
                    || ReplayInputMerge.ClockInstant(raw.AvailableNs) < clock.GetUtcNow())
                    throw new InvalidDataException("REPLAY.INITIAL_HISTORY_SOURCE_OR_INTERVAL_MISMATCH");
                ordinals[raw.Source] = raw.Ordinal; previousAvailability = raw.AvailableNs;
                var executableTrade = (raw.Presence & 2) != 0 && (raw.TradeFlags & 2) == 0
                    && raw.Action == (byte)'T' && raw.TradeSize > 0 && raw.Price is > 0 and < long.MaxValue;
                if (initializationPublicationStartUtc is { } suffixStart)
                {
                    if (ReplayInputMerge.ClockInstant(raw.AvailableNs) < suffixStart) { Apply(raw, true); continue; }
                    heldTrade |= executableTrade;
                }
                else if (executableTrade || !heldTrade)
                {
                    foreach (var previous in held) Apply(previous, true);
                    held.Clear();
                    heldTrade = executableTrade;
                }
                // Warmup trades deliberately do not populate the live-price
                // cache. Keep a bounded genuine suffix so its last trade and
                // subsequent quotes can prime that private cache exactly once.
                if (held.Count >= 65_536) throw new InvalidDataException("REPLAY.INITIAL_HISTORY_SUFFIX_CAPACITY");
                held.Add(raw);
            }
            move = null;
            if (held.Count == 0) throw new InvalidDataException("REPLAY.INITIAL_HISTORY_EMPTY");
            if (initializationPublicationStartUtc is not null && !heldTrade)
                throw new InvalidDataException("REPLAY.INITIAL_HISTORY_SUFFIX_HAS_NO_GENUINE_TRADE");
            native.CompleteWarmup(binding.Instrument);
            foreach (var last in held) Apply(last, false);
            market.SealInitialHistory();
            clock.AdvanceClockTo(businessStartUtc); native.AdvanceClock(businessStartUtc);
            return new(native, clock, market, sources, admitted, businessStartUtc, publications.ToArray(),
                initializationPublicationStartUtc ?? ReplayInputMerge.ClockInstant(held[0].EventNs).AddTicks(-1));
        }
        catch (Exception error)
        {
            failure = error;
            barrier.Fence(); market.Dispose(); native.StopAdmission();
            if (error is OperationCanceledException && deadline.IsCancellationRequested && !physicalCancellation.IsCancellationRequested)
                throw new TimeoutException("REPLAY.INITIAL_HISTORY_PHYSICAL_DEADLINE", error);
            throw;
        }
        finally
        {
            // A cancelled read must finish before iterator disposal, independently
            // of the now-expired operation deadline. Cleanup does not certify work.
            var cleanupBudget = physicalBudget < TimeSpan.FromSeconds(5) ? physicalBudget : TimeSpan.FromSeconds(5);
            try
            {
                await lifetime.CancelAsync().WaitAsync(cleanupBudget, TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
                if (move is { } pending)
                    try { await pending.WaitAsync(cleanupBudget, TimeProvider.System, CancellationToken.None).ConfigureAwait(false); }
                    catch when (pending.IsCompleted) { _ = pending.Exception; }
                await input.DisposeAsync().AsTask().WaitAsync(cleanupBudget, TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception cleanup) when (failure is not null)
            { throw new AggregateException("Initial history failed and bounded source cleanup failed.", failure, cleanup); }
        }

        void Apply(ReplayMarketFrame raw, bool warming)
        {
            token.ThrowIfCancellationRequested();
            var at = ReplayInputMerge.ClockInstant(raw.AvailableNs);
            clock.AdvanceClockTo(at); native.AdvanceClock(at);
            raw.Sequence = checked(++admitted); raw.Warmup = warming ? (byte)1 : (byte)0;
            var output = native.Apply(raw);
            if (output.AlreadyCommitted || warming && output.Count != 0)
                throw new InvalidDataException("REPLAY.INITIAL_HISTORY_PUBLICATION_MISMATCH");
            if (!warming)
            {
                if (output.Count == 0) throw new InvalidDataException("REPLAY.INITIAL_HISTORY_VIEW_MISSING");
                if (output.Count > 0) { market.PrimeInitialHistory(output.First, clock.Identity); publications.Add(output.First); }
                if (output.Count > 1) { market.PrimeInitialHistory(output.Second, clock.Identity); publications.Add(output.Second); }
            }
            // This path has admitted no external work: only native memory and
            // its private read view. Business acknowledgements start later.
            native.Acknowledge(raw.Sequence);
        }
    }
}
