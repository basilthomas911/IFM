namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Run state selected independently of resident actor lifetime.</summary>
public sealed class ResidentReplayRunContext
{
    object? state;
    internal ResidentReplayRunContext(ReplayTimeProvider clock, ReplayCausalBarrier barrier,
        ReplayCausalWorkRegistry work, object state)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(barrier);
        ArgumentNullException.ThrowIfNull(work); ArgumentNullException.ThrowIfNull(state);
        work.RequireBinding(clock, barrier);
        if (clock.Identity != barrier.Identity) throw new InvalidOperationException("REPLAY.RESIDENT.CONTEXT_BINDING_MISMATCH");
        Clock = clock; Barrier = barrier; Work = work; this.state = state;
    }
    public Guid RunId => Clock.Identity.RunId;
    public ReplayTimeProvider Clock { get; }
    public ReplayCausalBarrier Barrier { get; }
    public ReplayCausalWorkRegistry Work { get; }
    public object State => Volatile.Read(ref state) ?? throw new ObjectDisposedException(nameof(ResidentReplayRunContext));
    public T RequireState<T>() where T : class => State as T
        ?? throw new InvalidOperationException("REPLAY.RESIDENT.RUN_STATE_TYPE_MISMATCH");
    internal bool Released => Volatile.Read(ref state) is null;
    internal void Release() => Interlocked.Exchange(ref state, null);
}
