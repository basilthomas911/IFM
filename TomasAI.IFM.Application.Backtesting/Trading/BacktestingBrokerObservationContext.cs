using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using System.Threading.Channels;

namespace TomasAI.IFM.Application.Backtesting.Trading;

/// <summary>Retains the originating frame across the real emulator checkpoint,
/// order callback cursor and coalesced account snapshot publication. Entries are
/// bounded and worker-local; a lost worker must fail/reset rather than resume.</summary>
public sealed class BacktestingBrokerObservationContext : IEmulatorObservationCommitTracker, IBrokerObservationReplayContext, IDisposable
{
    readonly object sync = new();
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalWorkRegistry registry;
    readonly Dictionary<Guid, Entry> entries = [];
    readonly List<AccountReceipt> refreshes = [];
    readonly Dictionary<Guid, MessageOrigin> accountOrigins = [];
    readonly AsyncLocal<Guid?> activeOrder = new();
    readonly Channel<bool> accountWakeups = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite, AllowSynchronousContinuations = false });
    readonly string account;
    readonly int capacity;
    Guid? activeFrame;
    bool retired;
    IEmulatorObservationCommitTracker? materialObserver;

    /// <summary>Bind before effects. Prepare captures the actual matching cut; the existing
    /// ledger's post-save confirmation publishes it. No source-row persistence is added.</summary>
    public void BindMaterialObserver(IEmulatorObservationCommitTracker observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (sync)
        {
            if (retired || entries.Count != 0 || refreshes.Count != 0 || materialObserver is not null)
                throw new InvalidOperationException("REPLAY.BROKER_MATERIAL_OBSERVER_BINDING_NOT_ADMITTED");
            materialObserver = observer;
        }
    }

    public BacktestingBrokerObservationContext(ReplayTimeProvider clock, ReplayCausalWorkRegistry registry,
        string accountAlias, int maximumObservationsPerFrame = 10_000)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        registry.RequireClock(clock);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountAlias);
        if (maximumObservationsPerFrame is < 1 or > 100_000) throw new ArgumentOutOfRangeException(nameof(maximumObservationsPerFrame));
        account = accountAlias; capacity = maximumObservationsPerFrame;
    }

    public IEmulatorObservationCommit? Prepare(IReadOnlyList<FrameworkBrokerObservation> facts, long accountGeneration, long commitRevision)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Count == 0) return null;
        if (facts.Count > 128) throw new InvalidOperationException("REPLAY.BROKER_COMMIT_CAPACITY_EXCEEDED");
        if (accountGeneration <= 0 || commitRevision <= 0) throw new ArgumentOutOfRangeException(nameof(commitRevision));
        lock (sync)
        {
            EnsureFrame();
            var prepared = new List<Entry>(facts.Count); var created = new List<Entry>(facts.Count);
            try
            {
                foreach (var fact in facts)
                {
                    if (fact.ObservationId == Guid.Empty || fact.AccountAlias != account || fact.SourceEpoch <= 0 ||
                        fact.SourceSequence <= 0 || fact.OccurredAtUtc.Kind != DateTimeKind.Utc || fact.OccurredAtUtc != clock.GetUtcNow().UtcDateTime)
                        throw new InvalidDataException("REPLAY.BROKER_OBSERVATION_SOURCE_MISMATCH");
                    if (entries.TryGetValue(fact.ObservationId, out var existing))
                    {
                        if (existing.Fact != fact || existing.Account.Generation != accountGeneration || existing.Account.Revision != commitRevision)
                            throw new InvalidDataException("REPLAY.BROKER_OBSERVATION_ID_REUSED");
                        prepared.Add(existing); continue;
                    }
                    CheckCapacity();
                    var origin = MessageOrigins.Capture(new object(), clock);
                    IReplayDeferredWork? orderWork = null, accountWork;
                    try
                    {
                        if (fact.Kind != FrameworkObservationKind.AccountSnapshot)
                            orderWork = registry.RegisterDeferredWork(origin, "emulator-order-observation/" + fact.ObservationId.ToString("N"));
                        // An order-only commit also advances the account snapshot
                        // sequence. Track that real committed head, without
                        // inventing an AccountSnapshot broker fact.
                        accountWork = registry.RegisterDeferredWork(origin, "emulator-account-view/" + fact.ObservationId.ToString("N"));
                    }
                    catch { orderWork?.RejectBeforeAdmission(); throw; }
                    var value = new Entry(fact, orderWork, new(accountGeneration, commitRevision, accountWork));
                    entries.Add(fact.ObservationId, value); created.Add(value); prepared.Add(value);
                }
                return new Commit(this, prepared.ToArray(), created.ToArray(),
                    materialObserver?.Prepare(facts, accountGeneration, commitRevision));
            }
            catch
            {
                foreach (var value in created) { Reject(value); entries.Remove(value.Fact.ObservationId); }
                throw;
            }
        }
    }

    public void VerifyOwner(IBacktestingEmulatorClock expected, string accountAlias)
    {
        if (expected is not BacktestingEmulatorClock replay || !ReferenceEquals(replay.ReplayClock, clock) || accountAlias != account)
            throw new InvalidOperationException("REPLAY.BROKER_OBSERVATION_OWNER_MISMATCH");
    }

    public IDisposable? EnterOrder(Guid observationId)
    {
        lock (sync)
        {
            if (!entries.TryGetValue(observationId, out var value))
            {
                if (registry.RequiresFrames) throw new InvalidOperationException("REPLAY.BROKER_ORDER_OBSERVATION_NOT_ADMITTED");
                return null;
            }
            if (value.Fact.Kind == FrameworkObservationKind.AccountSnapshot || value.OrderCompleted)
                throw new InvalidOperationException("REPLAY.BROKER_ORDER_OBSERVATION_NOT_PENDING");
            // The real order reader supplies only committed ledger facts. This
            // closes the race with the post-save admission notification.
            value.OrderWork?.ConfirmAdmitted();
            var scope = value.OrderWork?.EnterProcessingContext(); var previous = activeOrder.Value;
            activeOrder.Value = observationId; return new OrderScope(this, previous, scope);
        }
    }

    public void ConfirmOrderPublished(Guid observationId)
    {
        lock (sync)
        {
            if (!entries.TryGetValue(observationId, out var value))
            {
                if (registry.RequiresFrames) throw new InvalidOperationException("REPLAY.BROKER_ORDER_OBSERVATION_NOT_ADMITTED");
                return;
            }
            if (value.Fact.Kind == FrameworkObservationKind.AccountSnapshot) throw new InvalidOperationException("REPLAY.BROKER_ORDER_OBSERVATION_KIND_MISMATCH");
            if (!value.OrderCompleted) { value.OrderWork?.ConfirmCompleted(); value.OrderCompleted = true; }
        }
    }

    public void RestoreOrderPublicationOrigin(Guid observationId, object publication)
    {
        ArgumentNullException.ThrowIfNull(publication);
        // Explicit reconciliation already owns its current command frame; it
        // must not be mislabeled as the old deferred callback being replayed.
        if (activeOrder.Value != observationId) return;
        lock (sync)
        {
            var value = entries[observationId];
            value.PublicationOrigin ??= MessageOrigins.Capture(new object(), clock);
            MessageOrigins.Restore(publication, value.PublicationOrigin);
        }
    }
    public void RestoreAccountPublicationOrigin(Guid snapshotId, object publication)
    {
        ArgumentNullException.ThrowIfNull(publication);
        if (snapshotId == Guid.Empty) throw new ArgumentOutOfRangeException(nameof(snapshotId));
        lock (sync)
        {
            EnsureFrame();
            if (!accountOrigins.TryGetValue(snapshotId, out var origin))
            {
                if (accountOrigins.Count >= capacity) throw new InvalidOperationException("REPLAY.BROKER_PUBLICATION_CAPACITY_EXCEEDED");
                origin = MessageOrigins.Capture(new object(), clock); accountOrigins.Add(snapshotId, origin);
            }
            MessageOrigins.Restore(publication, origin);
        }
    }
    sealed class OrderScope(BacktestingBrokerObservationContext owner, Guid? previous, IDisposable? inner) : IDisposable
    {
        public void Dispose() { try { inner?.Dispose(); } finally { owner.activeOrder.Value = previous; } }
    }

    public IDisposable? EnterAccountSnapshot(long generation, long sourceSequence)
    {
        lock (sync)
        {
            var covered = AccountEntries(generation, sourceSequence);
            if (covered.Length == 0)
            {
                if (registry.RequiresFrames) throw new InvalidOperationException("REPLAY.BROKER_ACCOUNT_SNAPSHOT_NOT_ADMITTED");
                return null;
            }
            foreach (var value in covered) value.Work?.ConfirmAdmitted();
            return covered.LastOrDefault(value => value.Work is not null)?.Work?.EnterProcessingContext();
        }
    }

    public void ConfirmAccountSnapshotPublished(long generation, long sourceSequence)
    {
        lock (sync) foreach (var value in AccountEntries(generation, sourceSequence))
            { value.Work?.ConfirmCompleted(); value.Completed = true; }
    }

    IEnumerable<AccountReceipt> Accounts => entries.Values.Select(value => value.Account).Concat(refreshes);
    AccountReceipt[] AccountEntries(long generation, long sourceSequence) => Accounts.Where(value => !value.Completed &&
        value.Generation == generation && value.Revision <= sourceSequence).OrderBy(value => value.Revision).ToArray();
    static void Reject(Entry value) { value.OrderWork?.RejectBeforeAdmission(); value.Account.Work?.RejectBeforeAdmission(); }
    sealed class AccountReceipt(long generation, long revision, IReplayDeferredWork? work)
    {
        internal long Generation { get; } = generation;
        internal long Revision { get; } = revision;
        internal IReplayDeferredWork? Work { get; } = work;
        internal bool Completed;
        internal bool Settled => Work is null || Completed;
    }
    sealed class Entry(FrameworkBrokerObservation fact, IReplayDeferredWork? orderWork, AccountReceipt account)
    {
        internal FrameworkBrokerObservation Fact { get; } = fact;
        internal IReplayDeferredWork? OrderWork { get; } = orderWork;
        internal AccountReceipt Account { get; } = account;
        internal bool OrderCompleted;
        internal MessageOrigin? PublicationOrigin;
        internal bool Settled => (OrderWork is null || OrderCompleted) && Account.Settled;
    }
    sealed class Commit(BacktestingBrokerObservationContext owner, Entry[] prepared, Entry[] created,
        IEmulatorObservationCommit? material) : IEmulatorObservationCommit
    {
        bool committed, rejected;
        public void ConfirmCommitted()
        {
            lock (owner.sync)
            {
                if (rejected) throw new InvalidOperationException("REPLAY.BROKER_COMMIT_PREVIOUSLY_REJECTED");
                if (committed) return;
                foreach (var value in prepared) { value.OrderWork?.ConfirmAdmitted(); value.Account.Work?.ConfirmAdmitted(); } committed = true;
                owner.accountWakeups.Writer.TryWrite(true);
                // A source-proof observer failure cannot suppress the normal committed
                // account publication wakeup. The material state is already durable.
                material?.ConfirmCommitted();
            }
        }
        public void ConfirmNotCommitted()
        {
            lock (owner.sync)
            {
                if (committed) throw new InvalidOperationException("REPLAY.BROKER_COMMIT_ALREADY_CONFIRMED");
                if (rejected) return;
                foreach (var value in created) { Reject(value); owner.entries.Remove(value.Fact.ObservationId); }
                material?.ConfirmNotCommitted();
                rejected = true;
            }
        }
    }

    void CheckCapacity()
    {
        if (entries.Count + refreshes.Count >= capacity) throw new InvalidOperationException("REPLAY.BROKER_OBSERVATION_CAPACITY_EXCEEDED");
    }
    void EnsureFrame()
    {
        ObjectDisposedException.ThrowIf(retired, this);
        var frame = clock.ReplayFrameId;
        if (frame == activeFrame) return;
        if (entries.Values.Any(value => !value.Settled) || refreshes.Any(value => !value.Settled))
            throw new InvalidOperationException("REPLAY.BROKER_PREVIOUS_FRAME_UNSETTLED");
        entries.Clear(); refreshes.Clear(); accountOrigins.Clear(); activeFrame = frame;
    }
    public bool ControlledAccountPublication => true;
    public bool HasPendingAccountSnapshots { get { lock (sync) return Accounts.Any(value => !value.Completed); } }
    public async ValueTask WaitForAccountPublicationAsync(CancellationToken cancellationToken) =>
        _ = await accountWakeups.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Schedules a real account read under the current source/timer
    /// frame. It does not fabricate a financial fact or change ledger revisions.</summary>
    public void RequestAccountRefresh(long generation, long sourceSequence)
    {
        if (generation <= 0 || sourceSequence < 0) throw new ArgumentOutOfRangeException(nameof(sourceSequence));
        lock (sync)
        {
            EnsureFrame(); CheckCapacity();
            var work = registry.RegisterDeferredWork(MessageOrigins.Capture(new object(), clock), "emulator-account-refresh");
            refreshes.Add(new(generation, sourceSequence, work)); work?.ConfirmAdmitted();
            accountWakeups.Writer.TryWrite(true);
        }
    }
    /// <summary>Callbacks run only when the replay coordinator dispatches logical
    /// timers under a causal root. Physical polling cannot create replay work.</summary>
    public ITimer CreateAccountRefreshTimer(Func<(long Generation, long SourceSequence)> readHead, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(readHead);
        if (interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
        return clock.CreateTimer(_ => { var head = readHead(); RequestAccountRefresh(head.Generation, head.SourceSequence); }, null, interval, interval);
    }
    public void Dispose() { lock (sync) { retired = true; accountWakeups.Writer.TryComplete(); } }
}
