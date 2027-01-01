using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Resident dispatch router; never guesses an active Run or replaces actors.
/// Explicit callback leases retain their original context until disposed.</summary>
public sealed partial class ResidentReplayRunRouter : IActorMessageOriginScope, IActorMessageCompletionObserver,
    IReplayCausalMessageTracker, IReplayDurableEffectTracker, IReplayDeferredWorkTracker, IReplayClockBinding
{
    readonly object sync = new();
    readonly Dictionary<Guid, Entry> contexts = [];
    readonly HashSet<Guid> identities = [];
    readonly AsyncLocal<Scope?> current = new();
    readonly int maximumRunIdentities;

    /// <param name="maximumRunIdentities">Bounds resident identity memory; released Run IDs cannot be reused.</param>
    public ResidentReplayRunRouter(int maximumRunIdentities = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRunIdentities);
        this.maximumRunIdentities = maximumRunIdentities;
    }
    public int RetainedContextCount { get { lock (sync) return contexts.Count; } }
    public int RegisteredIdentityCount { get { lock (sync) return identities.Count; } }
    public bool IsCurrent(ResidentReplayRunContext context)
    {
        var scope=current.Value;
        return scope is not null && scope.IsAlive && !context.Released && ReferenceEquals(scope.Context,context);
    }
    public TimeProvider BusinessClock => RequireCurrent().Clock;

    public ResidentReplayRunContext Register(ReplayTimeProvider clock, ReplayCausalBarrier barrier,
        ReplayCausalWorkRegistry work, object state)
    {
        var context = new ResidentReplayRunContext(clock, barrier, work, state);
        lock (sync)
        {
            if (identities.Contains(context.RunId)) throw new InvalidOperationException("REPLAY.RESIDENT.RUN_ID_REUSED");
            if (identities.Count >= maximumRunIdentities) throw new InvalidOperationException("REPLAY.RESIDENT.IDENTITY_CAPACITY_EXCEEDED");
            identities.Add(context.RunId); contexts.Add(context.RunId, new(context));
        }
        return context;
    }

    public ResidentReplayRunContext RequireCurrent()
    {
        var scope = current.Value;
        if (scope is null || !scope.IsAlive || scope.Context.Released)
            throw new InvalidOperationException("REPLAY.RESIDENT.EXPLICIT_RUN_SCOPE_REQUIRED");
        return scope.Context;
    }

    /// <summary>Explicit coordinator/callback entry. UI selection is not an implicit routing source.</summary>
    public IDisposable EnterRun(ResidentReplayRunContext context)
    {
        lock (sync)
        {
            var entry = RequireRegistered(context);
            var financialScope = FinancialDecisionStateScope.Enter(context.RunId);
            entry.Active++;
            var scope = new Scope(this, entry, current.Value, financialScope); current.Value = scope; return scope;
        }
    }

    public CapturedRun CaptureCurrent()
    {
        var context = RequireCurrent();
        lock (sync)
        {
            var entry = RequireRegistered(context); entry.Captured++;
            return new CapturedRun(this, entry);
        }
    }

    /// <summary>Release after actual financial/source ownership and callback leases join.
    /// Neither acknowledges causal work nor disposes shared actors/services.</summary>
    public void Release(ResidentReplayRunContext context)
    {
        lock (sync)
        {
            var entry = RequireRegistered(context);
            RequireIndependentReleased(context);
            if (entry.Active != 0 || entry.Captured != 0 || context.Barrier.OutstandingCount != 0 || context.Clock.NextTimerUtc is not null)
                throw new InvalidOperationException("REPLAY.RESIDENT.RUN_STILL_OWNED");
            contexts.Remove(context.RunId); context.Release();
            independentRuns.Remove(context.RunId);
            FinancialDecisionStateInvalidation.RetireRun(context.RunId);
        }
    }

    /// <summary>Check callback ownership before closing private storage; permit the coordinator's own scope.</summary>
    public void RequireReleaseReady(ResidentReplayRunContext context)
    {
        lock(sync)
        {
            var entry=RequireRegistered(context);
            RequireIndependentReleased(context);
            var coordinator=IsCurrent(context)?1:0;
            if(entry.Active!=coordinator||entry.Captured!=0||context.Barrier.OutstandingCount!=0||context.Clock.NextTimerUtc is not null)
                throw new InvalidOperationException("REPLAY.RESIDENT.RUN_STILL_OWNED");
        }
    }

    public IDisposable? Enter(IActorMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var context = Resolve(message.Origin);
        return EnterOwned(context, () => context.Work.Enter(message));
    }

    public IDisposable? EnterBatch(IReadOnlyList<IActorMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0) throw new ArgumentException("An admitted batch is required.", nameof(messages));
        var context = Resolve(messages[0].Origin);
        foreach (var message in messages)
            if (!ReferenceEquals(context, Resolve(message.Origin)))
                throw new InvalidDataException("REPLAY.RESIDENT.BATCH_RUN_MISMATCH");
        return EnterOwned(context, () => context.Work.EnterBatch(messages));
    }

    public void CompleteProcessing(IActorMessage message, bool succeeded)
    {
        ArgumentNullException.ThrowIfNull(message);
        var context = Resolve(message.Origin);
        using var scope = EnterRun(context);
        context.Work.CompleteProcessing(message, succeeded);
    }

    ResidentReplayRunContext Resolve(MessageOrigin? origin)
    {
        if (origin?.RunId is not { } run || origin.Generation is not { } generation)
            throw new InvalidDataException("REPLAY.RESIDENT.MESSAGE_RUN_IDENTITY_REQUIRED");
        lock (sync)
        {
            if (!contexts.TryGetValue(run, out var entry)) throw new InvalidOperationException("REPLAY.RESIDENT.UNKNOWN_OR_RELEASED_RUN");
            var context = entry.Context;
            if (generation != context.Clock.WorkerGenerationId || origin.ClockDomainId != context.Clock.ClockDomainId)
                throw new InvalidDataException("REPLAY.RESIDENT.MESSAGE_CLOCK_IDENTITY_MISMATCH");
            return context;
        }
    }

    IDisposable EnterOwned(ResidentReplayRunContext context, Func<IDisposable?> enter)
    {
        var outer = EnterRun(context);
        try
        {
            var inner = enter();
            return inner switch
            {
                IActorCompletedDeliveryScope => new CompletedScope(outer, inner),
                IActorPendingDeliveryBatchScope pending => new PendingScope(outer, inner, pending.PendingMessages),
                _ => new CombinedScope(outer, inner)
            };
        }
        catch { outer.Dispose(); throw; }
    }

    Entry RequireRegistered(ResidentReplayRunContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!contexts.TryGetValue(context.RunId, out var entry) || !ReferenceEquals(entry.Context, context) || context.Released)
            throw new InvalidOperationException("REPLAY.RESIDENT.UNKNOWN_OR_RELEASED_RUN");
        return entry;
    }

    internal sealed class Entry(ResidentReplayRunContext context)
    {
        internal ResidentReplayRunContext Context { get; } = context;
        internal int Active, Captured;
    }

    sealed class Scope(ResidentReplayRunRouter owner, Entry entry, Scope? previous, IDisposable financialScope) : IDisposable
    {
        int disposed;
        internal bool IsAlive => Volatile.Read(ref disposed) == 0;
        internal ResidentReplayRunContext Context => entry.Context;
        public void Dispose()
        {
            lock (owner.sync)
            {
                if (!IsAlive) return;
                if (!ReferenceEquals(owner.current.Value, this))
                    throw new InvalidOperationException("REPLAY.RESIDENT.SCOPE_DISPOSE_OUT_OF_ORDER");
                financialScope.Dispose();
                owner.current.Value = previous; Volatile.Write(ref disposed, 1); entry.Active--;
            }
        }
    }

    class CombinedScope(IDisposable outer, IDisposable? inner) : IDisposable
    {
        int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { inner?.Dispose(); } finally { outer.Dispose(); }
        }
    }
    sealed class CompletedScope(IDisposable outer, IDisposable inner) : CombinedScope(outer, inner), IActorCompletedDeliveryScope;
    sealed class PendingScope(IDisposable outer, IDisposable inner, IReadOnlyList<IActorMessage> pending)
        : CombinedScope(outer, inner), IActorPendingDeliveryBatchScope
    {
        public IReadOnlyList<IActorMessage> PendingMessages => pending;
    }

    public sealed class CapturedRun : IDisposable
    {
        readonly ResidentReplayRunRouter owner;
        readonly Entry entry;
        bool disposed;
        internal CapturedRun(ResidentReplayRunRouter owner, Entry entry) { this.owner = owner; this.entry = entry; }
        public ResidentReplayRunContext Context => entry.Context;
        public IDisposable Enter()
        {
            lock (owner.sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return owner.EnterRun(entry.Context);
            }
        }
        public void Dispose()
        {
            lock (owner.sync)
            {
                if (disposed) return;
                disposed = true; entry.Captured--;
            }
        }
    }
}
