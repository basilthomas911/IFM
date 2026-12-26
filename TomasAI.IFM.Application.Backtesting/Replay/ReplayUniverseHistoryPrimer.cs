using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Two authenticated file passes locate each contract's genuine last-trade suffix without buffering a session.
/// The second pass primes all native lanes chronologically; no broker, application publisher or timer runs here.</summary>
public static class ReplayUniverseHistoryPrimer
{
    public static async Task<ReplayInitialHistoryReceipt> PrimeAsync(ReplayUniverseEpoch native, ReplayTimeProvider clock,
        ReplayCausalBarrier barrier, ReplayMarketState market, ReplayUniverseInputSource source, DateTimeOffset businessStart,
        TimeSpan physicalBudget, CancellationToken cancellation)
    {
        var contracts = market.RequireInitialHistoryOwners(clock);
        var initial = clock.GetUtcNow();
        if (native.Generation != clock.WorkerGenerationId || clock.Identity != barrier.Identity || businessStart <= initial
            || businessStart.Offset != TimeSpan.Zero || physicalBudget <= TimeSpan.Zero || physicalBudget > TimeSpan.FromMinutes(30)
            || !contracts.ToHashSet().SetEquals(source.ContractsBySource.Values))
            throw new InvalidDataException("REPLAY.UNIVERSE.HISTORY_OWNER_MISMATCH");
        using var deadline = new CancellationTokenSource(physicalBudget, TimeProvider.System);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, deadline.Token);
        var token = lifetime.Token;
        var tails = new Dictionary<string, (uint Source, ulong Ordinal, DateTimeOffset Cutoff)>();
        long total = 0;
        try
        {
            await foreach (var item in source.ReadRange(initial, businessStart, physicalBudget).WithCancellation(token).ConfigureAwait(false))
            {
                var binding = Validate(item); var raw = item.Payload; total++;
                if ((raw.Presence & 2) != 0 && (raw.TradeFlags & 2) == 0 && raw.Action == (byte)'T'
                    && raw.TradeSize > 0 && raw.Price is > 0 and < long.MaxValue)
                    tails[binding.ContractId] = (raw.Source, raw.Ordinal, ReplayInputMerge.ClockInstant(raw.EventNs).AddTicks(-1));
            }
            if (contracts.Any(contract => !tails.ContainsKey(contract.ContractId)))
                throw new ReplayNoCoverageException("GenuineInitialTradeForEveryRequiredContract");
            var warmed = new HashSet<string>(); var publications = new List<LivePublication>(); ulong admitted = 0;
            await foreach (var item in source.ReadRange(initial, businessStart, physicalBudget).WithCancellation(token).ConfigureAwait(false))
            {
                var binding = Validate(item); var raw = item.Payload;
                if (raw.Source == tails[binding.ContractId].Source && raw.Ordinal == tails[binding.ContractId].Ordinal)
                { native.CompleteContractWarmup(binding); warmed.Add(binding.ContractId); }
                var ready = warmed.Contains(binding.ContractId); var at = ReplayInputMerge.ClockInstant(raw.AvailableNs);
                clock.AdvanceClockTo(at); native.AdvanceClock(at);
                raw.Sequence = checked(++admitted); raw.Warmup = ready ? (byte)0 : (byte)1;
                var output = native.Apply(raw);
                if (output.AlreadyCommitted || !ready && output.Count != 0)
                    throw new InvalidDataException("REPLAY.UNIVERSE.HISTORY_PUBLICATION_MISMATCH");
                if (ready)
                {
                    if (publications.Count + output.Count > 65536) throw new InvalidDataException("REPLAY.UNIVERSE.HISTORY_SUFFIX_CAPACITY");
                    if (output.Count > 0) { market.PrimeInitialHistory(output.First, clock.Identity); publications.Add(output.First); }
                    if (output.Count > 1) { market.PrimeInitialHistory(output.Second, clock.Identity); publications.Add(output.Second); }
                }
                native.Acknowledge(raw.Sequence);
            }
            if ((ulong)total != admitted || warmed.Count != contracts.Count)
                throw new InvalidDataException("REPLAY.UNIVERSE.HISTORY_PASSES_DIFFER");
            market.SealInitialHistory(); clock.AdvanceClockTo(businessStart); native.AdvanceClock(businessStart);
            var cutoffs = tails.ToDictionary(pair => pair.Key, pair => pair.Value.Cutoff, StringComparer.Ordinal);
            return new(native, clock, market, source.SourceBindings, admitted, businessStart, publications.ToArray(),
                cutoffs.Values.Min(), cutoffs, initial);
        }
        catch
        { barrier.Fence(); market.Dispose(); native.StopAdmission(); throw; }

        ReplayContractBinding Validate(ReplayScheduledInput<ReplayMarketFrame> item)
        {
            var raw = item.Payload;
            if (!source.SourceBindings.TryGetValue(item.SourceId, out var id) || id != raw.Source
                || !source.ContractsBySource.TryGetValue(id, out var binding) || raw.Instrument != binding.Instrument || raw.Publisher != binding.Publisher
                || raw.Sequence != 0 || raw.Warmup != 0 || raw.Ordinal != (ulong)item.SourceOrdinal || raw.AvailableNs != item.AvailabilityNs
                || raw.EventNs != item.EventNs || raw.ReceiveNs != item.ReceiveNs
                || ReplayInputMerge.ClockInstant(raw.AvailableNs) < initial || ReplayInputMerge.ClockInstant(raw.AvailableNs) >= businessStart)
                throw new InvalidDataException("REPLAY.UNIVERSE.HISTORY_SOURCE_MISMATCH");
            return binding;
        }
    }
}
