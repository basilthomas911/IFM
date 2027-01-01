using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>
/// Explicit UTC replay clock. Moving time and dispatching due callbacks are separate
/// operations so the coordinator can acknowledge the native clock before releasing work.
/// Physical socket/database/process watchdogs must keep TimeProvider.System.
/// </summary>
public sealed class ReplayTimeProvider : TimeProvider, IMessageFrameClockIdentity
{
    readonly object sync = new();
    readonly SortedSet<ReplayTimer> scheduled = new(Comparer<ReplayTimer>.Create((left, right) =>
    {
        var due = left.Due.CompareTo(right.Due);
        return due != 0 ? due : left.Sequence.CompareTo(right.Sequence);
    }));
    readonly int capacity;
    DateTimeOffset now;
    long nextSequence;
    bool dispatching;
    readonly AsyncLocal<FrameScope?> frameScope = new();

    public ReplayGeneration Identity { get; }
    public Guid WorkerGenerationId { get; }
    public string ClockDomainId { get; }
    Guid? IMessageClockIdentity.RunId => Identity.RunId;
    Guid? IMessageClockIdentity.Generation => WorkerGenerationId;

    /// <summary>Captured causal frame only; the clock domain remains stable for the run.</summary>
    public Guid? ReplayFrameId => frameScope.Value?.Read();

    /// <summary>Scopes newly created messages and explicitly restores received frame identity.</summary>
    public IDisposable EnterReplayFrame(Guid runId, Guid generation, Guid frameId)
    {
        if (runId != Identity.RunId || generation != WorkerGenerationId || frameId == Guid.Empty)
            throw new InvalidOperationException("REPLAY.GENERATION_OR_FRAME_FENCED");
        var scope = new FrameScope(this, frameScope.Value, frameId);
        frameScope.Value = scope;
        return scope;
    }

    sealed class FrameScope(ReplayTimeProvider owner, FrameScope? previous, Guid frame) : IDisposable
    {
        int disposed;
        internal Guid Read()
        {
            if (Volatile.Read(ref disposed) != 0) throw new InvalidOperationException("REPLAY.CAUSAL_SCOPE_EXPIRED");
            return frame;
        }
        public void Dispose()
        {
            if (Volatile.Read(ref disposed) != 0) return;
            if (!ReferenceEquals(owner.frameScope.Value, this)) throw new InvalidOperationException("REPLAY.CAUSAL_SCOPE_DISPOSE_OUT_OF_ORDER");
            Interlocked.Exchange(ref disposed, 1);
            owner.frameScope.Value = previous;
        }
    }

    public ReplayTimeProvider(DateTimeOffset initialUtc, ReplayGeneration identity, int maximumScheduledTimers = 100_000)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (initialUtc == default) throw new ArgumentException("A non-default replay UTC instant is required.", nameof(initialUtc));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumScheduledTimers);
        Identity = identity;
        var generationText = identity.Generation.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
        ClockDomainId = "backtesting/" + identity.RunId.ToString("N") + "/" + generationText;
        // Existing origin/native contracts use a GUID epoch while lifecycle
        // commands use a positive sequence. Bind them deterministically without
        // changing either persisted wire type or reset registry serialization.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("IFM.Backtesting.WorkerGeneration.v1:" + identity.RunId.ToString("N") + ":" + generationText));
        hash[6] = (byte)((hash[6] & 15) | 128); // RFC 9562 custom UUID version 8.
        hash[8] = (byte)((hash[8] & 63) | 128);
        WorkerGenerationId = new Guid(hash.AsSpan(0, 16), bigEndian: true);
        now = initialUtc.ToUniversalTime();
        capacity = maximumScheduledTimers;
    }

    public override DateTimeOffset GetUtcNow() { lock (sync) return now; }
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() { lock (sync) return now.UtcTicks; }
    public DateTimeOffset? NextTimerUtc { get { lock (sync) return scheduled.Count == 0 ? null : scheduled.Min!.Due; } }

    // Only the business scheduler identifies reviewed idle housekeeping timers. Every
    // other timer, including one-shots, stops coalescing at its original due instant.
    internal long CoalesceIdlePeriodicTimersBefore(DateTimeOffset boundary,IReadOnlyCollection<ITimer> candidates)
    {
        lock(sync)
        {
            if(dispatching)throw new InvalidOperationException("REPLAY.TIMER_DISPATCH_IN_PROGRESS");
            boundary=boundary.ToUniversalTime();if(boundary<=now)return 0;
            var eligible=candidates.OfType<ReplayTimer>().Where(t=>t.IsOwnedBy(this)&&t.Period>TimeSpan.Zero&&scheduled.Contains(t)).ToHashSet();
            if(eligible.Count==0)return 0;
            foreach(var timer in scheduled)if(!eligible.Contains(timer)&&timer.Due<boundary){boundary=timer.Due;break;}
            // Keep a bounded catch-up window so Exposure refresh precedes the last
            // normal financial-cache tick before a real source observation.
            var window=checked(eligible.Max(t=>t.Period.Ticks)*2);
            if(boundary.UtcTicks-now.UtcTicks<=window)return 0;
            var firstRetained=boundary.AddTicks(-window);long skipped=0;
            foreach(var timer in eligible.OrderBy(t=>t.Due).ThenBy(t=>t.Sequence))
            {
                if(timer.Due>=firstRetained)continue;
                var delta=firstRetained.UtcTicks-timer.Due.UtcTicks;
                var count=checked((delta-1)/timer.Period.Ticks+1);
                scheduled.Remove(timer);timer.Due=timer.Due.AddTicks(checked(count*timer.Period.Ticks));timer.Sequence=++nextSequence;scheduled.Add(timer);
                skipped=checked(skipped+count);
            }
            return skipped;
        }
    }

    // Skip only an already-reached next idle instant. Never move a timer across
    // an unreviewed callback or forecast past the incoming source observation.
    internal long CoalesceIdlePeriodicTimersAt(DateTimeOffset instant,IReadOnlyCollection<ITimer> candidates)
    {
        lock(sync)
        {
            if(dispatching)throw new InvalidOperationException("REPLAY.TIMER_DISPATCH_IN_PROGRESS");
            instant=instant.ToUniversalTime();
            if(instant<now||scheduled.Count==0||scheduled.Min!.Due!=instant)return 0;
            var eligible=candidates.OfType<ReplayTimer>().Where(t=>t.IsOwnedBy(this)&&t.Period>TimeSpan.Zero&&scheduled.Contains(t)).ToHashSet();
            var due=scheduled.TakeWhile(t=>t.Due==instant).ToArray();
            if(due.Any(t=>!eligible.Contains(t)))return 0;
            var protectedDue=scheduled.FirstOrDefault(t=>!eligible.Contains(t))?.Due;
            // Keep the last ordinary refresh before the cache/material boundary.
            // Its callback can publish freshness consumed by that protected timer.
            if(protectedDue is{} next&&due.Any(t=>next-instant<=t.Period))return 0;
            foreach(var timer in due)
            {
                scheduled.Remove(timer);timer.Due+=timer.Period;timer.Sequence=++nextSequence;scheduled.Add(timer);
            }
            return due.LongLength;
        }
    }

    /// <summary>Cannot skip an earlier logical timer or move backwards.</summary>
    public void AdvanceClockTo(DateTimeOffset instant)
    {
        lock (sync)
        {
            if (dispatching) throw new InvalidOperationException("REPLAY.TIMER_DISPATCH_IN_PROGRESS");
            instant = instant.ToUniversalTime();
            if (instant < now) throw new InvalidOperationException("REPLAY.CLOCK_REGRESSION");
            if (scheduled.Count != 0 && scheduled.Min!.Due < instant)
                throw new InvalidOperationException("REPLAY.DUE_TIMER_NOT_DISPATCHED");
            now = instant;
        }
    }

    /// <summary>
    /// Dispatch due callbacks in registration order for equal instants. The caller owns
    /// causal child registration and must drain this work before moving time again.
    /// </summary>
    public int DispatchDueTimers(int maximumCallbacks = 100_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCallbacks);
        lock (sync)
        {
            if (dispatching) throw new InvalidOperationException("REPLAY.TIMER_DISPATCH_IN_PROGRESS");
            dispatching = true;
        }
        var invoked = 0;
        try
        {
        while (true)
        {
            ReplayTimer timer;
            lock (sync)
            {
                if (scheduled.Count == 0 || scheduled.Min!.Due > now) return invoked;
                if (invoked >= maximumCallbacks) throw new InvalidOperationException("REPLAY.TIMER_CALLBACK_LIMIT_EXCEEDED");
                timer = scheduled.Min!;
                scheduled.Remove(timer);
                if (timer.Period > TimeSpan.Zero)
                {
                    timer.Due += timer.Period;
                    timer.Sequence = ++nextSequence;
                    scheduled.Add(timer);
                }
            }
            // Never invoke application work under the clock lock.
            timer.Callback(timer.State);
            invoked++;
        }
        }
        finally { lock (sync) dispatching = false; }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new ReplayTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    sealed class ReplayTimer(ReplayTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        internal bool IsOwnedBy(ReplayTimeProvider expected)=>ReferenceEquals(owner,expected);
        public TimerCallback Callback { get; } = callback;
        public object? State { get; } = state;
        public DateTimeOffset Due { get; set; }
        public TimeSpan Period { get; private set; }
        public long Sequence { get; set; }
        bool disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime < TimeSpan.Zero && dueTime != Timeout.InfiniteTimeSpan) throw new ArgumentOutOfRangeException(nameof(dueTime));
            if (period < TimeSpan.Zero && period != Timeout.InfiniteTimeSpan) throw new ArgumentOutOfRangeException(nameof(period));
            lock (owner.sync)
            {
                if (disposed) return false;
                var due = dueTime == Timeout.InfiniteTimeSpan ? (DateTimeOffset?)null : owner.now + dueTime;
                if (due is not null && !owner.scheduled.Contains(this) && owner.scheduled.Count >= owner.capacity)
                    throw new InvalidOperationException("REPLAY.TIMER_CAPACITY_EXCEEDED");
                owner.scheduled.Remove(this);
                Period = period;
                if (due is { } next)
                {
                    Due = next;
                    Sequence = ++owner.nextSequence;
                    owner.scheduled.Add(this);
                }
                return true;
            }
        }

        public void Dispose()
        {
            lock (owner.sync)
            {
                disposed = true;
                owner.scheduled.Remove(this);
            }
        }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
