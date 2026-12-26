using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Run-owned async business timers. Clock callbacks only enqueue due
/// work; the native frame dispatcher awaits it inside the actual timer frame.
/// No Task.Run or registration-frame ExecutionContext is retained.</summary>
public sealed class ReplayBusinessScheduler : IReplayBusinessScheduler, IDisposable
{
    readonly object sync = new();
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ReplayStageTimings? stageTimings;
    readonly Dictionary<string, Registration> registrations = new(StringComparer.Ordinal);
    readonly Queue<Registration> due = new();
    bool retired, dispatching;
    public TimeProvider BusinessClock => clock;
    public event Action<string>? CallbackCompleted;
    public IReadOnlyList<string> RegisteredOwners
    { get { lock (sync) return registrations.Keys.Order(StringComparer.Ordinal).ToArray(); } }

    /// <summary>BackgroundService.StartAsync does not wait for ExecuteAsync in
    /// .NET 10. Qualify actual schedule registration before admitting the first
    /// source frame; do not infer it from service construction.</summary>
    public async Task WaitForOwnersAsync(IReadOnlyCollection<string> owners, TimeSpan physicalBudget, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(owners);
        if (owners.Count is < 1 or > 128 || owners.Any(string.IsNullOrWhiteSpace)
            || owners.Distinct(StringComparer.Ordinal).Count() != owners.Count || physicalBudget <= TimeSpan.Zero)
            throw new ArgumentException("Bounded distinct business owners and a physical deadline are required.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(physicalBudget);
        string[] missing = [];
        try
        {
            while (true)
            {
                lock (sync)
                {
                    ObjectDisposedException.ThrowIf(retired, this);
                    missing = owners.Where(owner => !registrations.ContainsKey(owner)).ToArray();
                }
                if (missing.Length == 0) return;
                await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException error) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        { throw new TimeoutException("REPLAY.BUSINESS_TIMER_OWNERS_NOT_READY:" + string.Join(',', missing), error); }
    }

    public ReplayBusinessScheduler(ReplayTimeProvider clock, ReplayCausalBarrier barrier, ReplayCausalWorkRegistry registry, ReplayStageTimings? stageTimings = null)
    {
        this.stageTimings = stageTimings;
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        ArgumentNullException.ThrowIfNull(registry); registry.RequireBinding(clock, barrier);
    }
    public IDisposable Schedule(string owner, TimeSpan dueTime, TimeSpan period, Func<CancellationToken, ValueTask> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        if (string.IsNullOrWhiteSpace(owner) || owner.Length > 128 || dueTime < TimeSpan.Zero
            || period != Timeout.InfiniteTimeSpan && period <= TimeSpan.Zero)
            throw new ArgumentException("An identified logical schedule and nonnegative due time are required.");
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (registrations.Count >= 128 || registrations.ContainsKey(owner))
                throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_OWNER_OR_CAPACITY_CONFLICT");
            var registration = new Registration(this, owner, execute, stageTimings?.RegisterOwner(owner));
            registrations.Add(owner, registration);
            try { registration.Timer = clock.CreateTimer(_ => Enqueue(registration), null, dueTime, period); }
            catch { registrations.Remove(owner); throw; }
            return registration;
        }
    }
    void Enqueue(Registration registration)
    {
        lock (sync)
        {
            if (retired || registration.Retired) return;
            if (clock.ReplayFrameId is null || registration.Pending)
                throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_DISPATCH_NOT_ADMITTED");
            registration.Pending = true; due.Enqueue(registration);
        }
    }
    public async ValueTask DispatchDueAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        frame.RequireOwner(barrier);
        if (clock.ReplayFrameId != frame.FrameId) throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_FRAME_FENCED");
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (dispatching) throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_CONCURRENT_DISPATCH");
            dispatching = true;
        }
        try
        {
            var executions=0;
            while (true)
            {
                physicalCancellation.ThrowIfCancellationRequested();
                if(++executions>100000)throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_CALLBACK_LIMIT_EXCEEDED");
                // Awaited owners may replace a session and register due-now work. Join it in this same frame.
                clock.DispatchDueTimers();
                Registration registration;
                lock (sync)
                {
                    if (!due.TryDequeue(out registration!)) return;
                    registration.Pending = false;
                    if (registration.Retired) continue;
                }
                frame.RequireOwner(barrier);
                using var timing = registration.TimingOwner is { } owner ? stageTimings?.BeginOwner(owner) ?? default : default;
                await registration.Execute(physicalCancellation).ConfigureAwait(false);
                timing.Succeed();
                CallbackCompleted?.Invoke(registration.Name);
            }
        }
        finally { lock (sync) dispatching = false; }
    }
    sealed class Registration(ReplayBusinessScheduler owner, string name, Func<CancellationToken, ValueTask> execute, ReplayStageTimings.OwnerHandle? timingOwner) : IDisposable
    {
        internal string Name => name;
        internal ReplayStageTimings.OwnerHandle? TimingOwner => timingOwner;
        internal ITimer? Timer;
        internal bool Retired, Pending;
        internal Func<CancellationToken, ValueTask> Execute => execute;
        public void Dispose()
        {
            lock (owner.sync)
            {
                if (Retired) return;
                Retired = true; Timer?.Dispose(); owner.registrations.Remove(name);
            }
        }
    }
    public void Dispose()
    {
        lock (sync)
        {
            if (retired) return;
            retired = true;
            foreach (var registration in registrations.Values.ToArray()) registration.Dispose();
            due.Clear();
        }
    }
}
