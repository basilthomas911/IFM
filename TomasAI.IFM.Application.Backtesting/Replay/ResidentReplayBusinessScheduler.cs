using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Resident application scheduler port. Registrations and execution remain owned by their original Run.</summary>
public sealed class ResidentReplayBusinessScheduler : IReplayBusinessScheduler
{
    readonly ResidentReplayRunRouter router;
    readonly ResidentReplayTimeProvider clock;
    public ResidentReplayBusinessScheduler(ResidentReplayRunRouter router, ResidentReplayTimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(router); ArgumentNullException.ThrowIfNull(clock);
        clock.RequireRouter(router); this.router = router; this.clock = clock;
    }
    public TimeProvider BusinessClock => clock;
    public IReadOnlyList<string> RegisteredOwners => RequireScheduler(router.RequireCurrent()).RegisteredOwners;
    public bool HasDueWork => RequireScheduler(router.RequireCurrent()).HasDueWork;

    public IDisposable Schedule(string owner, TimeSpan dueTime, TimeSpan period, Func<CancellationToken, ValueTask> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        var captured = router.CaptureCurrent();
        try
        {
            var registration = new CapturedRegistration(captured, execute);
            registration.Attach(RequireScheduler(captured.Context).Schedule(owner, dueTime, period, registration.ExecuteAsync));
            return registration;
        }
        catch { captured.Dispose(); throw; }
    }

    public async Task WaitForOwnersAsync(IReadOnlyCollection<string> owners, TimeSpan physicalBudget, CancellationToken token)
    {
        var context = router.RequireCurrent();
        using var scope = router.EnterRun(context);
        await RequireScheduler(context).WaitForOwnersAsync(owners, physicalBudget, token).ConfigureAwait(false);
    }

    public async ValueTask DispatchDueAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        var context = router.RequireCurrent();
        using var scope = router.EnterRun(context);
        await RequireScheduler(context).DispatchDueAsync(frame, physicalCancellation).ConfigureAwait(false);
    }

    public async ValueTask DispatchFiniteDueAsync(ReplayCausalBarrier.Work frame, IReadOnlySet<string> finiteOwners,
        CancellationToken physicalCancellation)
    {
        var context = router.RequireCurrent();
        using var scope = router.EnterRun(context);
        await RequireScheduler(context).DispatchFiniteDueAsync(frame, finiteOwners, physicalCancellation).ConfigureAwait(false);
    }

    static ReplayBusinessScheduler RequireScheduler(ResidentReplayRunContext context)
    {
        var scheduler = context.RequireState<IResidentReplaySchedulerRunState>().Scheduler;
        if (!ReferenceEquals(scheduler.BusinessClock, context.Clock))
            throw new InvalidOperationException("REPLAY.RESIDENT.SCHEDULER_CLOCK_OWNER_MISMATCH");
        return scheduler;
    }

    sealed class CapturedRegistration(ResidentReplayRunRouter.CapturedRun capture,
        Func<CancellationToken, ValueTask> execute) : IDisposable, IAsyncDisposable
    {
        readonly object sync = new();
        IDisposable? registration;
        bool disposed;
        int executing;
        TaskCompletionSource? joined;
        internal void Attach(IDisposable value)
        {
            lock (sync)
            {
                if (disposed) value.Dispose(); else registration = value;
            }
        }
        internal async ValueTask ExecuteAsync(CancellationToken token)
        {
            IDisposable scope;
            lock (sync)
            {
                if (disposed) return;
                scope = capture.Enter(); executing++;
            }
            try { await execute(token).ConfigureAwait(false); }
            finally
            {
                try { scope.Dispose(); }
                finally
                {
                    lock (sync)
                    {
                        executing--;
                        if (disposed && executing == 0) joined?.TrySetResult();
                    }
                }
            }
        }
        public void Dispose()
        {
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                try { registration?.Dispose(); } finally { capture.Dispose(); }
                if (executing == 0) joined?.TrySetResult();
            }
        }
        public ValueTask DisposeAsync()
        {
            Dispose();
            lock (sync)
            {
                if (executing == 0) return ValueTask.CompletedTask;
                joined ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                return new(joined.Task);
            }
        }
    }
}
