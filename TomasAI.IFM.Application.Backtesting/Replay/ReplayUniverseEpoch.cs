using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public sealed record ReplayNativeSourceRoute(uint Source, ReplayContractBinding Contract, IReplayMarketEpoch Epoch);

/// <summary>One global application sequence over independently fenced native dataset lanes.
/// Only the child which consumed a frame may acknowledge it; all clocks wait for that acknowledgement.</summary>
public sealed class ReplayUniverseEpoch : IReplayMarketEpoch
{
    readonly Dictionary<uint, ReplayNativeSourceRoute> routes;
    readonly IReplayMarketEpoch[] epochs;
    readonly Dictionary<IReplayMarketEpoch, ulong> sequences = new(ReferenceEqualityComparer.Instance);
    readonly object gate = new();
    ulong admitted, pending;
    IReplayMarketEpoch? pendingOwner;
    bool stopped, disposed;
    public Guid Generation { get; }
    public ReplayUniverseEpoch(Guid generation, IReadOnlyList<ReplayNativeSourceRoute> routes)
    {
        if (generation == Guid.Empty || routes.Count is < 1 or > 128 || routes.Any(route => route.Source == 0
            || route.Epoch.Generation != generation || route.Contract.Instrument == 0 || route.Contract.Publisher == 0))
            throw new ArgumentException("Exact native universe source owners are required.");
        Generation = generation;
        this.routes = routes.ToDictionary(route => route.Source);
        epochs = routes.Select(route => route.Epoch).Distinct<IReplayMarketEpoch>(ReferenceEqualityComparer.Instance).ToArray();
        foreach (var epoch in epochs) sequences.Add(epoch, 0);
    }
    public void Register(uint instrument, ushort publisher, string contract, long tickNanounits, bool sessionVwap)
        => throw new InvalidOperationException("REPLAY.UNIVERSE.REGISTRATIONS_FROZEN");
    public void RegisterSource(uint source, ReadOnlySpan<uint> instruments)
        => throw new InvalidOperationException("REPLAY.UNIVERSE.REGISTRATIONS_FROZEN");
    public void CompleteWarmup(uint instrument)
    {
        var matches = routes.Values.Where(route => route.Contract.Instrument == instrument).Select(route => route.Contract).Distinct().ToArray();
        if (matches.Length != 1) throw new InvalidOperationException("REPLAY.UNIVERSE.AMBIGUOUS_INSTRUMENT");
        CompleteContractWarmup(matches[0]);
    }
    public void CompleteContractWarmup(ReplayContractBinding contract)
    {
        lock (gate)
        {
            RequireAdmission();
            if (pending != 0) throw new InvalidOperationException("REPLAY.UNIVERSE.PENDING_FRAME");
            var owners = routes.Values.Where(route => route.Contract == contract).Select(route => route.Epoch)
                .Distinct<IReplayMarketEpoch>(ReferenceEqualityComparer.Instance).ToArray();
            if (owners.Length != 1) throw new InvalidOperationException("REPLAY.UNIVERSE.CONTRACT_OWNER_MISMATCH");
            owners[0].CompleteWarmup(contract.Instrument);
        }
    }
    public void AdvanceClock(DateTimeOffset utc)
    {
        lock (gate)
        {
            RequireAdmission(); if (pending != 0) throw new InvalidOperationException("REPLAY.UNIVERSE.PENDING_FRAME");
            try { foreach (var epoch in epochs) epoch.AdvanceClock(utc); }
            catch { stopped = true; throw; }
        }
    }
    public ReplayPublications Apply(ReplayMarketFrame input)
    {
        lock (gate)
        {
            RequireOpen();
            if (stopped || pending != 0 || input.Sequence != checked(admitted + 1)
                || !routes.TryGetValue(input.Source, out var route) || route.Contract.Instrument != input.Instrument
                || route.Contract.Publisher != input.Publisher)
                throw new InvalidDataException("REPLAY.UNIVERSE.INPUT_FENCED");
            // Keep a pending owner even when Apply fails: partial native work cannot be skipped or acknowledged.
            pending = input.Sequence; pendingOwner = route.Epoch;
            input.Sequence = checked(sequences[route.Epoch] + 1);
            var output = route.Epoch.Apply(input);
            if (output.AlreadyCommitted || output.Count > 2) throw new InvalidDataException("REPLAY.UNIVERSE.UNEXPECTED_NATIVE_RESULT");
            foreach (var publication in output.Count switch { 0 => Array.Empty<LivePublication>(), 1 => [output.First], _ => new[] { output.First, output.Second } })
                if (publication.Source.Lane != route.Contract.Lane || publication.Source.Instrument != route.Contract.Instrument)
                    throw new InvalidDataException("REPLAY.UNIVERSE.PUBLICATION_FENCED");
            admitted = pending;
            sequences[route.Epoch] = input.Sequence;
            return output;
        }
    }
    public void Acknowledge(ulong sequence)
    {
        lock (gate)
        {
            RequireOpen();
            if (pending == 0 || pending != sequence || admitted != sequence || pendingOwner is null)
                throw new InvalidOperationException("REPLAY.UNIVERSE.ACK_FENCED");
            pendingOwner.Acknowledge(sequences[pendingOwner]); pending = 0; pendingOwner = null;
        }
    }
    public void StopAdmission()
    {
        lock (gate)
        {
            if (disposed) return; stopped = true;
            List<Exception> failures = [];
            foreach (var epoch in epochs) try { epoch.StopAdmission(); } catch (Exception error) { failures.Add(error); }
            if (failures.Count != 0) throw new AggregateException("Native universe admission stop failed.", failures);
        }
    }
    void RequireOpen() => ObjectDisposedException.ThrowIf(disposed, this);
    void RequireAdmission() { RequireOpen(); if (stopped) throw new InvalidOperationException("REPLAY.UNIVERSE.STOPPED"); }
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return; disposed = true;
            List<Exception> failures = [];
            foreach (var epoch in epochs) try { epoch.Dispose(); } catch (Exception error) { failures.Add(error); }
            if (failures.Count != 0) throw new AggregateException("Native universe disposal failed.", failures);
        }
    }
}
