using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Resident clock port with explicitly selected Run-owned time and provenance.
/// Timers keep their original Run when another Run is subsequently selected.</summary>
public sealed class ResidentReplayTimeProvider(ResidentReplayRunRouter router) : TimeProvider, IMessageFrameClockIdentity
{
    readonly ResidentReplayRunRouter router = router ?? throw new ArgumentNullException(nameof(router));
    /// <summary>Checks the exact resident context router before composing another stable service port.</summary>
    public void RequireRouter(ResidentReplayRunRouter expected)
    {
        if (!ReferenceEquals(router, expected)) throw new InvalidOperationException("REPLAY.RESIDENT.CLOCK_ROUTER_MISMATCH");
    }
    ReplayTimeProvider Clock => router.RequireCurrent().Clock;
    public override DateTimeOffset GetUtcNow() => Clock.GetUtcNow();
    public override TimeZoneInfo LocalTimeZone => Clock.LocalTimeZone;
    public override long TimestampFrequency => Clock.TimestampFrequency;
    public override long GetTimestamp() => Clock.GetTimestamp();
    public string ClockDomainId => Clock.ClockDomainId;
    public Guid? RunId => Clock.Identity.RunId;
    public Guid? Generation => Clock.WorkerGenerationId;
    public Guid? ReplayFrameId => Clock.ReplayFrameId;
    public IDisposable EnterReplayFrame(Guid runId, Guid generation, Guid frameId)
        => Clock.EnterReplayFrame(runId, generation, frameId);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var capture = router.CaptureCurrent();
        try { return new ResidentTimer(capture, callback, state, dueTime, period); }
        catch { capture.Dispose(); throw; }
    }

    sealed class ResidentTimer : ITimer
    {
        readonly object sync = new();
        readonly ResidentReplayRunRouter.CapturedRun capture;
        readonly TimerCallback callback;
        readonly object? state;
        readonly ITimer timer;
        TaskCompletionSource? joined;
        int activeCallbacks;
        bool disposed;

        internal ResidentTimer(ResidentReplayRunRouter.CapturedRun capture, TimerCallback callback, object? state,
            TimeSpan dueTime, TimeSpan period)
        {
            this.capture = capture; this.callback = callback; this.state = state;
            timer = capture.Context.Clock.CreateTimer(_ => Invoke(), null, dueTime, period);
        }

        void Invoke()
        {
            IDisposable scope;
            lock (sync)
            {
                if (disposed) return;
                scope = capture.Enter(); activeCallbacks++;
            }
            try { callback(state); }
            finally
            {
                try { scope.Dispose(); }
                finally
                {
                    lock (sync)
                    {
                        activeCallbacks--;
                        if (disposed && activeCallbacks == 0) joined?.TrySetResult();
                    }
                }
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (sync) return !disposed && timer.Change(dueTime, period);
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                try { timer.Dispose(); }
                finally { capture.Dispose(); }
                if (activeCallbacks == 0) joined?.TrySetResult();
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            lock (sync)
            {
                if (activeCallbacks == 0) return ValueTask.CompletedTask;
                joined ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                return new(joined.Task);
            }
        }
    }
}
