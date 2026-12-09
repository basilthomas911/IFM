using System.Collections.Immutable;
using System.Diagnostics;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public enum ReplayStage
{
    SourceRead, NativeClock, NativeApply, NativeAcknowledge, RawDispatch,
    TimerDispatch, CausalDrain, QuoteProjectionFlush, QuotePublication
}

public sealed record ReplayStageTiming(string Name, long Count, long Succeeded, long Failed,
    long Units, long ElapsedTicks, long MaxTicks, double ElapsedMilliseconds, double MaxMilliseconds);

public sealed record ReplayStageTimingSnapshot(bool Enabled, long StopwatchFrequency,
    long OwnerOverflowRegistrations, long DroppedScopes, int ActiveScopes, bool Complete,
    ImmutableArray<ReplayStageTiming> Stages, ImmutableArray<ReplayStageTiming> Owners,
    long DependencyWaits, long DependencyCaptureFailures, long DependencyCaptureTruncations,
    long DependencyOverflowRegistrations, ImmutableArray<ReplayStageTiming> Dependencies);

/// <summary>Bounded physical diagnostics only. No callback, I/O, logical clock or replay scheduling decisions.</summary>
public sealed class ReplayStageTimings
{
    public const int MaximumOwners = 128;
    public const int MaximumConcurrentScopes = 4096;
    const int StageCount = 9;
    const int OverflowIndex = StageCount + MaximumOwners;
    const int DependencyStart = OverflowIndex + 1;
    const int DependencyOverflowIndex = DependencyStart + MaximumOwners;
    readonly object gate = new();
    readonly Dictionary<string, int> owners = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> dependencies = new(StringComparer.Ordinal);
    readonly Counter[] counters = Enumerable.Range(0, DependencyOverflowIndex + 1).Select(_ => new Counter()).ToArray();
    readonly int[] free = Enumerable.Range(0, MaximumConcurrentScopes).ToArray();
    readonly long[] leases = new long[MaximumConcurrentScopes];
    int freeCount = MaximumConcurrentScopes;
    int enabled;
    long nextLease, overflowRegistrations, droppedScopes;
    long dependencyWaits, dependencyCaptureFailures, dependencyCaptureTruncations, dependencyOverflowRegistrations;
    public bool Enabled => Volatile.Read(ref enabled) != 0;

    public void Enable() => Volatile.Write(ref enabled, 1);

    public readonly struct OwnerHandle
    {
        internal readonly ReplayStageTimings? Owner;
        internal readonly int Index;
        internal OwnerHandle(ReplayStageTimings owner, int index) { Owner = owner; Index = index; }
    }

    public OwnerHandle RegisterOwner(string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (owner.Length > 128) throw new ArgumentOutOfRangeException(nameof(owner));
        lock (gate)
        {
            if (owners.TryGetValue(owner, out var index)) return new(this, index);
            if (owners.Count == MaximumOwners)
            {
                Interlocked.Increment(ref overflowRegistrations);
                return new(this, OverflowIndex);
            }
            index = StageCount + owners.Count;
            owners.Add(owner, index);
            return new(this, index);
        }
    }

    internal void ObserveDependencyWait() => Interlocked.Increment(ref dependencyWaits);
    internal void DependencyCaptureFailed() => Interlocked.Increment(ref dependencyCaptureFailures);
    internal void DependencyCaptureTruncated() => Interlocked.Increment(ref dependencyCaptureTruncations);
    internal OwnerHandle RegisterDependency(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if(name.Length>128)throw new ArgumentOutOfRangeException(nameof(name));
        lock(gate)
        {
            if(dependencies.TryGetValue(name,out var index))return new(this,index);
            if(dependencies.Count==MaximumOwners)
            {
                Interlocked.Increment(ref dependencyOverflowRegistrations);
                return new(this,DependencyOverflowIndex);
            }
            index=DependencyStart+dependencies.Count;dependencies.Add(name,index);return new(this,index);
        }
    }

    public Scope Begin(ReplayStage stage, long units = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(units);
        if ((uint)stage >= StageCount) throw new ArgumentOutOfRangeException(nameof(stage));
        return BeginCore((int)stage, units);
    }

    public Scope BeginOwner(OwnerHandle owner, long units = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(units);
        if (!ReferenceEquals(owner.Owner, this)) throw new ArgumentException("Foreign timing owner handle.", nameof(owner));
        return BeginCore(owner.Index, units);
    }

    Scope BeginCore(int counter, long units)
    {
        if (Volatile.Read(ref enabled) == 0) return default;
        int slot; long stamp;
        lock (gate)
        {
            if (freeCount == 0) { Interlocked.Increment(ref droppedScopes); return default; }
            slot = free[--freeCount];
            stamp = checked(++nextLease << 2);
            Volatile.Write(ref leases[slot], stamp | 1);
        }
        return new(this, slot, stamp, counter, units, Stopwatch.GetTimestamp());
    }

    /// <summary>Copy-safe, allocation-free lease. Success must be marked explicitly; disposal otherwise records failure.</summary>
    public readonly struct Scope : IDisposable
    {
        readonly ReplayStageTimings? owner;
        readonly int slot, counter;
        readonly long stamp, units, started;
        internal Scope(ReplayStageTimings owner, int slot, long stamp, int counter, long units, long started)
        { this.owner = owner; this.slot = slot; this.stamp = stamp; this.counter = counter; this.units = units; this.started = started; }
        public void Succeed()
        {
            if (owner is not null) Interlocked.CompareExchange(ref owner.leases[slot], stamp | 2, stamp | 1);
        }
        public void Dispose()
        {
            if (owner is null) return;
            var observed = Volatile.Read(ref owner.leases[slot]);
            while (observed == (stamp | 1) || observed == (stamp | 2))
            {
                var previous = Interlocked.CompareExchange(ref owner.leases[slot], stamp | 3, observed);
                if (previous == observed)
                {
                    owner.counters[counter].Record(observed == (stamp | 2), units, Math.Max(0, Stopwatch.GetTimestamp() - started));
                    lock (owner.gate) owner.free[owner.freeCount++] = slot;
                    return;
                }
                observed = previous;
            }
        }
    }

    public ReplayStageTimingSnapshot Snapshot()
    {
        lock (gate)
        {
            var stages = Enumerable.Range(0, StageCount).Select(index => counters[index].Read(((ReplayStage)index).ToString())).ToImmutableArray();
            var names = owners.OrderBy(item => item.Value).Select(item => counters[item.Value].Read(item.Key)).ToList();
            names.Add(counters[OverflowIndex].Read("OwnerOverflow"));
            var overflow = Interlocked.Read(ref overflowRegistrations);
            var dropped = Interlocked.Read(ref droppedScopes);
            var active = MaximumConcurrentScopes - freeCount;
            var isEnabled = Volatile.Read(ref enabled) != 0;
            var dependencyNames=dependencies.OrderBy(item=>item.Value).Select(item=>counters[item.Value].Read(item.Key)).ToList();
            dependencyNames.Add(counters[DependencyOverflowIndex].Read("DependencyOverflow"));
            var captureFailures=Interlocked.Read(ref dependencyCaptureFailures);
            var truncations=Interlocked.Read(ref dependencyCaptureTruncations);
            var dependencyOverflow=Interlocked.Read(ref dependencyOverflowRegistrations);
            return new(isEnabled, Stopwatch.Frequency, overflow,
                dropped, active, isEnabled && overflow == 0 && dropped == 0 && active == 0 && captureFailures == 0 && truncations == 0 && dependencyOverflow == 0,
                stages, names.ToImmutableArray(),Interlocked.Read(ref dependencyWaits),captureFailures,truncations,dependencyOverflow,dependencyNames.ToImmutableArray());
        }
    }

    sealed class Counter
    {
        readonly object sync = new();
        long count, succeeded, failed, units, elapsed, maximum;
        internal void Record(bool success, long measuredUnits, long ticks)
        {
            lock (sync)
            {
                count++; if (success) succeeded++; else failed++;
                units += measuredUnits; elapsed += ticks; maximum = Math.Max(maximum, ticks);
            }
        }
        internal ReplayStageTiming Read(string name)
        {
            lock (sync) return new(name, count, succeeded, failed, units, elapsed, maximum,
                elapsed * 1000d / Stopwatch.Frequency, maximum * 1000d / Stopwatch.Frequency);
        }
    }
}
