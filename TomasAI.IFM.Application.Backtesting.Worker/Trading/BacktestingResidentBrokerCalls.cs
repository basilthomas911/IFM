using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Operation-boundary routing only. There is deliberately no latest/active Run fallback.</summary>
internal sealed class BacktestingResidentBrokerCalls(ResidentReplayRunRouter router)
{
    public BacktestingResidentEmulatorState Require()
    {
        var context = router.RequireCurrent();
        var state = context.RequireState<IBacktestingResidentEmulatorRunState>().Emulator;
        state.RequireOwner(context);
        return state;
    }

    public ValueTask<T> Invoke<T>(Func<BacktestingResidentEmulatorState, ValueTask<T>> operation)
    {
        var pending = operation(Require());
        return pending.IsCompleted ? pending : AwaitOwnedAsync(pending, router.CaptureCurrent());
    }

    public ValueTask<TResult> Invoke<TArgument, TResult>(TArgument argument, CancellationToken token,
        Func<BacktestingResidentEmulatorState, TArgument, CancellationToken, ValueTask<TResult>> operation)
    {
        // Static delegates keep the ordinary synchronous quote path free of a per-row closure.
        var pending = operation(Require(), argument, token);
        return pending.IsCompleted ? pending : AwaitOwnedAsync(pending, router.CaptureCurrent());
    }

    public ValueTask Invoke(Func<BacktestingResidentEmulatorState, ValueTask> operation)
    {
        var pending = operation(Require());
        return pending.IsCompleted ? pending : AwaitOwnedAsync(pending, router.CaptureCurrent());
    }

    static async ValueTask<T> AwaitOwnedAsync<T>(ValueTask<T> pending, ResidentReplayRunRouter.CapturedRun owner)
    {
        using (owner) return await pending.ConfigureAwait(false);
    }

    static async ValueTask AwaitOwnedAsync(ValueTask pending, ResidentReplayRunRouter.CapturedRun owner)
    {
        using (owner) await pending.ConfigureAwait(false);
    }

    public IAsyncEnumerable<T> Observe<T>(Func<BacktestingResidentEmulatorState, CancellationToken,
        IAsyncEnumerable<T>> observe, CancellationToken token)
    {
        // Bind at method invocation rather than the first MoveNext. Enumerating after the
        // UI selects another Run cannot redirect an original broker callback stream.
        var context = router.RequireCurrent();
        var state = Require();
        return new OwnedObservations<T>(router, context, state, observe, token);
    }

    sealed class OwnedObservations<T>(ResidentReplayRunRouter router, ResidentReplayRunContext context,
        BacktestingResidentEmulatorState state,
        Func<BacktestingResidentEmulatorState, CancellationToken, IAsyncEnumerable<T>> observe,
        CancellationToken token) : IAsyncEnumerable<T>
    {
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            // A scope must never span an iterator yield: the next MoveNext/Dispose
            // can run in another ExecutionContext. Retain ownership separately and
            // enter the exact captured Run for each actual enumerator operation.
            using var scope = router.EnterRun(context);
            var owner = router.CaptureCurrent();
            CancellationTokenSource? linked = null;
            try
            {
                var effective = token;
                if (cancellationToken.CanBeCanceled && cancellationToken != token)
                {
                    if (token.CanBeCanceled) { linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken); effective = linked.Token; }
                    else effective = cancellationToken;
                }
                return new OwnedEnumerator<T>(owner, observe(state, effective).GetAsyncEnumerator(effective), linked);
            }
            catch { linked?.Dispose(); owner.Dispose(); throw; }
        }
    }

    sealed class OwnedEnumerator<T>(ResidentReplayRunRouter.CapturedRun owner, IAsyncEnumerator<T> source,
        CancellationTokenSource? linked) : IAsyncEnumerator<T>
    {
        int disposed;
        public T Current => source.Current;
        public async ValueTask<bool> MoveNextAsync()
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            using var scope = owner.Enter();
            return await source.MoveNextAsync().ConfigureAwait(false);
        }
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try
            {
                using var scope = owner.Enter();
                await source.DisposeAsync().ConfigureAwait(false);
            }
            finally { owner.Dispose(); linked?.Dispose(); }
        }
    }
}
