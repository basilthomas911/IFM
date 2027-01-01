using System.Collections.Concurrent;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;

/// <summary>Explicit original-Run routing implemented by the Backtesting composition.</summary>
public interface IBrokerOrderObservationRunAccessor
{
    BrokerOrderObservationBridge.RunState RequireCurrent();
    IBrokerOrderObservationRunLease CaptureCurrent();
}

public interface IBrokerOrderObservationRunLease : IDisposable
{
    BrokerOrderObservationBridge.RunState State { get; }
    IDisposable Enter();
}

public sealed partial class BrokerOrderObservationBridge
{
    /// <summary>One logical reader's data; construction starts no actor, container or subscription.</summary>
    public sealed class RunState
    {
        public RunState(Guid runId, ITradeBroker broker) : this(broker)
        { if (runId == Guid.Empty) throw new ArgumentException("An explicit Run identity is required.", nameof(runId)); RunId = runId; }
        internal RunState(ITradeBroker broker) => Broker = broker ?? throw new ArgumentNullException(nameof(broker));
        public Guid RunId { get; }
        public ITradeBroker Broker { get; }
        internal readonly SemaphoreSlim Lifecycle = new(1, 1);
        internal CancellationTokenSource? Stop;
        internal Task? Reader;
    }

    readonly RunState defaultState;
    readonly ConcurrentDictionary<RunState, byte> knownStates = new();
    readonly SemaphoreSlim applicationLifecycle = new(1, 1);
    bool applicationStopping;
    int disposed;
    RunState CurrentState => runContexts is null ? defaultState : runContexts.RequireCurrent();
    ITradeBroker broker => CurrentState.Broker;

    /// <summary>Attach only the explicit Run's stream. Resident application startup does not call this implicitly.</summary>
    public ValueTask AttachRunAsync()
    {
        if (runContexts is null) throw new InvalidOperationException("BrokerOrder.RESIDENT_RUN_ACCESSOR_REQUIRED");
        return StartStateAsync(runContexts.RequireCurrent(), runContexts);
    }

    /// <summary>Stop/join only the selected original Run. Other readers and shared actors remain alive.</summary>
    public ValueTask StopRunAsync()
    {
        if (runContexts is null) throw new InvalidOperationException("BrokerOrder.RESIDENT_RUN_ACCESSOR_REQUIRED");
        return StopStateAsync(runContexts.RequireCurrent());
    }

    async ValueTask StartStateAsync(RunState state, IBrokerOrderObservationRunAccessor? accessor)
    {
        await applicationLifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            if (applicationStopping) throw new InvalidOperationException("BrokerOrder.OBSERVATION_APPLICATION_STOPPING");
            await state.Lifecycle.WaitAsync().ConfigureAwait(false);
            try
            {
                if (state.Reader is not null) return;
                IBrokerOrderObservationRunLease? captured = accessor?.CaptureCurrent();
                if (captured is not null && !ReferenceEquals(captured.State, state))
                { captured.Dispose(); throw new InvalidOperationException("BrokerOrder.OBSERVATION_RUN_STATE_MISMATCH"); }
                state.Stop = new();
                knownStates.TryAdd(state, 0);
                try
                {
                    if (captured is null) state.Reader = RunAsync(state.Stop.Token);
                    else
                    {
                        var token = state.Stop.Token;
                        Task Start() => Task.Run(async () =>
                        {
                            using (captured)
                            using (captured.Enter()) await RunAsync(token).ConfigureAwait(false);
                        });
                        // A source frame/previous ambient scope must not become the reader's lifetime.
                        if (ExecutionContext.IsFlowSuppressed()) state.Reader = Start();
                        else { using var flow = ExecutionContext.SuppressFlow(); state.Reader = Start(); }
                    }
                }
                catch { captured?.Dispose(); state.Stop.Dispose(); state.Stop = null; knownStates.TryRemove(state, out _); throw; }
            }
            finally { state.Lifecycle.Release(); }
        }
        finally { applicationLifecycle.Release(); }
    }

    async ValueTask StopStateAsync(RunState state)
    {
        await state.Lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (state.Stop is not { } stop || state.Reader is not { } reader) return;
            await stop.CancelAsync().ConfigureAwait(false);
            try { await reader.ConfigureAwait(false); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { stop.Dispose(); state.Stop = null; state.Reader = null; knownStates.TryRemove(state, out _); }
        }
        finally { state.Lifecycle.Release(); }
    }
}
