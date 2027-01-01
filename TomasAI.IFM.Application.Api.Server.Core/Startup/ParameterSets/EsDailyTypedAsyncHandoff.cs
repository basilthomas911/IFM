using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyAsyncHandoffState(string Phase, Guid? GroupId = null, string? Reason = null);

/// <summary>One bounded material slot, never a strategy replay queue. Admission publishes immutable
/// references only. Encoding, normal durable submission and broker work run on the financial worker.
/// The normal single actor still makes the final pending/open-position admission decision.</summary>
public sealed class EsDailyTypedAsyncHandoff
{
    readonly Func<EsDailyRuntimeGroupResult, CancellationToken, ValueTask> dispatch;
    readonly Func<string?> openingBlockReason;
    readonly CancellationToken materialLifetime;
    readonly Func<Guid, bool>? reservePosition;
    readonly Func<Guid, EsDailyAsyncHandoffState>? completionState;
    readonly object gate = new();
    Task? active;
    int occupied;
    EsDailyAsyncHandoffState state = new("Idle");

    public EsDailyTypedAsyncHandoff(Func<EsDailyRuntimeGroupResult, CancellationToken, ValueTask> dispatch,
        Func<string?> openingBlockReason, CancellationToken materialLifetime)
        : this(dispatch, openingBlockReason, materialLifetime, null) { }

    public EsDailyTypedAsyncHandoff(Func<EsDailyRuntimeGroupResult, CancellationToken, ValueTask> dispatch,
        Func<string?> openingBlockReason, CancellationToken materialLifetime, Func<Guid, bool>? reservePosition, Func<Guid, EsDailyAsyncHandoffState>? completionState = null)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(openingBlockReason);
        this.dispatch = dispatch;
        this.openingBlockReason = openingBlockReason;
        this.materialLifetime = materialLifetime;
        this.reservePosition = reservePosition;
        this.completionState = completionState;
    }

    public EsDailyAsyncHandoffState State => Volatile.Read(ref state);
    public bool IsPending => Volatile.Read(ref occupied) != 0;

    public EsDailyAsyncHandoffState TrySubmit(EsDailyRuntimeGroupResult runtime, CancellationToken admission)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        if (!Monitor.TryEnter(gate)) return new("Rejected", runtime.Group.GroupId, "TradeSubmissionPending");
        try { return TrySubmitCore(runtime, admission); }
        finally { Monitor.Exit(gate); }
    }

    EsDailyAsyncHandoffState TrySubmitCore(EsDailyRuntimeGroupResult runtime, CancellationToken admission)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        if (admission.IsCancellationRequested) return new("Rejected", runtime.Group.GroupId, "AdmissionCancelled");
        if (materialLifetime.IsCancellationRequested) return new("Rejected", runtime.Group.GroupId, "MaterialOwnerStopping");
        // Reserve before checking the owner. Two waves can never both acquire this slot.
        if (Interlocked.CompareExchange(ref occupied, 1, 0) != 0)
            return new("Rejected", runtime.Group.GroupId, "TradeSubmissionPending");
        try
        {
            var previous = State;
            if (previous.Phase == "Unknown") return Reject("FinancialOutcomeUnknown");
            var blocked = openingBlockReason();
            if (blocked is not null) return Reject(blocked);
            if (reservePosition is not null && !reservePosition(runtime.Group.GroupId)) return Reject("PositionAdmissionChanged");
            var pending = new EsDailyAsyncHandoffState("Pending", runtime.Group.GroupId);
            Volatile.Write(ref state, pending);
            // Ownership is independent of the caller's token after acceptance. The task holds at
            // most one immutable group; no per-observation task or waiting order queue exists.
            lock (gate) active = Task.Run(async () =>
            {
                try
                {
                    await dispatch(runtime, materialLifetime).ConfigureAwait(false);
                    Volatile.Write(ref state, completionState?.Invoke(runtime.Group.GroupId) ?? new("AdmissionCompleted", runtime.Group.GroupId));
                }
                catch (Exception error)
                {
                    // A failed reply cannot prove no broker effect. Retain identity and fence entries.
                    Volatile.Write(ref state, new("Unknown", runtime.Group.GroupId, error.GetType().Name));
                    throw;
                }
                finally { Volatile.Write(ref occupied, 0); }
            });
            return pending; // Neither encoding nor a future financial result is awaited here.
        }
        catch
        {
            Volatile.Write(ref occupied, 0);
            throw;
        }

        EsDailyAsyncHandoffState Reject(string reason)
        {
            Volatile.Write(ref occupied, 0);
            return new("Rejected", runtime.Group.GroupId, reason);
        }
    }

    /// <summary>Called by owned source completion/recovery, never by strategy evaluation. This waits
    /// only for material admission; the normal financial owner separately owns fills and exits.</summary>
    public Task JoinAdmissionAsync(CancellationToken token)
    {
        lock (gate) return active is null ? Task.CompletedTask : active.WaitAsync(token);
    }
}
