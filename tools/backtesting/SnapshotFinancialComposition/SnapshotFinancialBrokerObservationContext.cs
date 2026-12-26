using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using System.Threading.Channels;

namespace Ifm.SnapshotFinancialComposition;

/// <summary>Retains the originating frame across the real emulator checkpoint,
/// order callback cursor and coalesced account snapshot publication. Entries are
/// bounded and worker-local; a lost worker must fail/reset rather than resume.</summary>
public sealed class SnapshotFinancialBrokerObservationContext : IEmulatorObservationCommitTracker, IBrokerObservationReplayContext, IDisposable
{
    readonly object sync = new();
    readonly SnapshotFinancialClock clock;
    readonly IReplayDeferredWorkTracker registry;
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

    public SnapshotFinancialBrokerObservationContext(SnapshotFinancialClock clock, IReplayDeferredWorkTracker registry,
        string accountAlias, int maximumObservationsPerFrame = 10_000)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        if (registry is not IReplayClockBinding binding || !ReferenceEquals(binding.BusinessClock,clock)) throw new InvalidOperationException("FINANCIAL.BROKER.OBSERVATION_EXACT_CLOCK_OWNER_REQUIRED");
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
                            orderWork = registry.RegisterDeferredWork(origin, "emulator-order-observation/" + fact.ObservationId.ToString("N")) ?? throw new InvalidOperationException("FINANCIAL.BROKER.DEFERRED_WORK_OWNER_REQUIRED");
                        // An order-only commit also advances the account snapshot
                        // sequence. Track that real committed head, without
                        // inventing an AccountSnapshot broker fact.
                        accountWork = registry.RegisterDeferredWork(origin, "emulator-account-view/" + fact.ObservationId.ToString("N")) ?? throw new InvalidOperationException("FINANCIAL.BROKER.DEFERRED_WORK_OWNER_REQUIRED");
                    }
                    catch { orderWork?.RejectBeforeAdmission(); throw; }
                    var value = new Entry(fact, orderWork, new(accountGeneration, commitRevision, accountWork));
                    entries.Add(fact.ObservationId, value); created.Add(value); prepared.Add(value);
                }
                return new Commit(this, prepared.ToArray(), created.ToArray());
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
        if (expected is not SnapshotFinancialEmulatorClock replay || !ReferenceEquals(replay.BusinessClock, clock) || accountAlias != account)
            throw new InvalidOperationException("REPLAY.BROKER_OBSERVATION_OWNER_MISMATCH");
    }
    public void RequireOriginalOwner(SnapshotFinancialClock actualClock,TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor originalOwner)
    {
        if(!ReferenceEquals(clock,actualClock)||registry is not IFinancialOriginalDeferredWorkOwner owned)
            throw new InvalidOperationException("FINANCIAL.BROKER.CONCRETE_DEFERRED_OWNER_REQUIRED");
        owned.RequireOriginalOwner(actualClock,originalOwner);
    }

    public void RequireOriginalOwner(SnapshotFinancialClock actualClock,TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor originalOwner,IReplayDeferredWorkTracker expectedTracker)
    {if(!ReferenceEquals(registry,expectedTracker))throw new InvalidDataException("FINANCIAL.BROKER.ORIGINAL_CALLBACK_TRACKER_REPLACED");RequireOriginalOwner(actualClock,originalOwner);}

    /// <summary>Joins only already observed callback receipts in the genuine current financial frame.
    /// A future order/fill lifetime is not a receipt and is not waited here.</summary>
    public ValueTask JoinActualCurrentFrameAsync(SnapshotFinancialClock actualClock,TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor originalOwner,CancellationToken token)
    {RequireOriginalOwner(actualClock,originalOwner);return ((IFinancialOriginalDeferredWorkOwner)registry).JoinActualObservedCurrentFrameAsync(actualClock,originalOwner,token);}

    public IDisposable? EnterOrder(Guid observationId)
    {
        lock (sync)
        {
            if (!entries.TryGetValue(observationId, out var value))
            {
                throw new InvalidOperationException("REPLAY.BROKER_ORDER_OBSERVATION_NOT_ADMITTED");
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
                throw new InvalidOperationException("REPLAY.BROKER_ORDER_OBSERVATION_NOT_ADMITTED");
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
    sealed class OrderScope(SnapshotFinancialBrokerObservationContext owner, Guid? previous, IDisposable? inner) : IDisposable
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
                throw new InvalidOperationException("REPLAY.BROKER_ACCOUNT_SNAPSHOT_NOT_ADMITTED");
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
    sealed class Commit(SnapshotFinancialBrokerObservationContext owner, Entry[] prepared, Entry[] created) : IEmulatorObservationCommit
    {
        bool committed, rejected;
        public void ConfirmCommitted()
        {
            lock (owner.sync)
            {
                if (rejected) throw new InvalidOperationException("REPLAY.BROKER_COMMIT_PREVIOUSLY_REJECTED");
                foreach (var value in prepared) { value.OrderWork?.ConfirmAdmitted(); value.Account.Work?.ConfirmAdmitted(); } committed = true;
                owner.accountWakeups.Writer.TryWrite(true);
            }
        }
        public void ConfirmNotCommitted()
        {
            lock (owner.sync)
            {
                if (committed) throw new InvalidOperationException("REPLAY.BROKER_COMMIT_ALREADY_CONFIRMED");
                if (rejected) return;
                foreach (var value in created) { Reject(value); owner.entries.Remove(value.Fact.ObservationId); }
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
        var frame = clock.ReplayFrameId ?? throw new InvalidOperationException("FINANCIAL.BROKER.ACTUAL_FRAME_REQUIRED");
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
            var work = registry.RegisterDeferredWork(MessageOrigins.Capture(new object(), clock), "emulator-account-refresh") ?? throw new InvalidOperationException("FINANCIAL.BROKER.DEFERRED_WORK_OWNER_REQUIRED");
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
    public (int Observations,int UnsettledOrders,int UnsettledAccounts,bool Retired) Inspect()
    {lock(sync)return(entries.Count,entries.Values.Count(x=>x.OrderWork is not null&&!x.OrderCompleted),Accounts.Count(x=>!x.Settled),retired);}
    public void Dispose()
    {
        lock(sync)
        {
            if(entries.Values.Any(x=>!x.Settled)||refreshes.Any(x=>!x.Settled))
                throw new InvalidOperationException("FINANCIAL.BROKER.UNJOINED_OBSERVATIONS_MUST_BE_RETAINED");
            retired=true;accountWakeups.Writer.TryComplete();
        }
    }
}
