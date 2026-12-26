using TomasAI.IFM.Application.Backtesting.Replay;
using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace Ifm.SnapshotFinancialCausality;

/// <summary>Bounded worker-local causal receipts tied to immutable persisted
/// message origins and the real transport/outbox acknowledgements. It cannot
/// resume trading after process loss; a fresh run must reset the worker/stores.</summary>
public sealed class FinancialCausalWorkRegistry : IReplayCausalMessageTracker, IReplayDurableEffectTracker,
    IActorMessageOriginScope, IActorMessageCompletionObserver, IReplayDeferredWorkTracker, IReplayClockBinding, IReplayPendingWorkDiagnostics, IFinancialOriginalDeferredWorkOwner
{
    TimeProvider IReplayClockBinding.BusinessClock => clock;
    readonly object sync = new();
    readonly SnapshotFinancialClock clock;readonly ReplayGeneration identity;
    readonly FinancialCausalBarrier barrier;
    readonly FinancialActorMessageOriginScope origins;
    readonly AsyncLocal<Context?> context = new();
    readonly Dictionary<Guid, Publication> publications = [];
    readonly Dictionary<(Guid Message, string Effect), Effect> effects = [];
    readonly List<Deferred> deferred = [];
    readonly int maximumMessages, maximumDestinations;
    int frameMaximumMessages,peakRetained,peakPending;bool frameBudgetConfigured;
    Guid activeFrame;
    bool required;

    readonly AttemptSupervisor physicalOwner;
    public FinancialCausalWorkRegistry(SnapshotFinancialClock clock,AttemptSupervisor originalOwner,int maximumMessagesPerFrame,int maximumDestinationsPerMessage,int maximumOutstanding)
    {
        this.clock=clock??throw new ArgumentNullException(nameof(clock));physicalOwner=originalOwner??throw new ArgumentNullException(nameof(originalOwner));
        identity=new(originalOwner.Identity.RunId??throw new InvalidDataException("FINANCIAL.CAUSAL.ORIGINAL_RUN_REQUIRED"),originalOwner.Identity.Generation??throw new InvalidDataException("FINANCIAL.CAUSAL.ORIGINAL_GENERATION_REQUIRED"));
        if(clock.RunId!=identity.RunId||clock.Generation is null||clock.Generation==Guid.Empty||maximumMessagesPerFrame<1||maximumMessagesPerFrame>originalOwner.Profile.QueueItems||maximumDestinationsPerMessage<1||maximumDestinationsPerMessage>originalOwner.Profile.InFlight||maximumOutstanding<1||maximumOutstanding>originalOwner.Profile.QueueItems)
            throw new InvalidDataException("FINANCIAL.CAUSAL.EXACT_CLOCK_AND_ORIGINAL_LIMITS_REQUIRED");
        barrier=new(identity,maximumOutstanding);origins=new(clock,barrier,identity);maximumMessages=maximumMessagesPerFrame;maximumDestinations=maximumDestinationsPerMessage;frameMaximumMessages=maximumMessages;
    }
    public long ReadQuiescentFrameSequence(){physicalOwner.Check();return barrier.QuiescentFrameSequence(identity);}
    public Guid RequireCurrentRootFrame(SnapshotFinancialClock actualClock,AttemptSupervisor actualOwner)
    {RequireOriginalOwner(actualClock,actualOwner);var root=context.Value?.Work??throw new InvalidOperationException("FINANCIAL.CAUSAL.ACTUAL_ROOT_REQUIRED");barrier.RequireCoordinatorRoot(root);if(clock.ReplayFrameId!=root.FrameId)throw new InvalidOperationException("FINANCIAL.CAUSAL.CLOCK_FRAME_MISMATCH");return root.FrameId;}
    public FinancialCausalBarrier.Work BeginFrame(long sequence){physicalOwner.Check();return barrier.BeginFrame(identity,sequence);}
    public async ValueTask JoinCurrentFrameChildrenAsync(CancellationToken token)
    {
        physicalOwner.Check();var root=context.Value?.Work??throw new InvalidOperationException("FINANCIAL.CAUSAL.ACTUAL_ROOT_REQUIRED");
        // This waits for current descendants, never the active root or a future quote/order lifetime.
        await WaitBoundedAsync(ct=>barrier.WaitForChildrenAsync(root,ct),token).ConfigureAwait(false);
    }
    public async ValueTask CompleteCurrentFrameAsync(CancellationToken token)
    {
        var root=context.Value?.Work??throw new InvalidOperationException("FINANCIAL.CAUSAL.ACTUAL_ROOT_REQUIRED");
        await JoinCurrentFrameChildrenAsync(token).ConfigureAwait(false);root.CompleteAfterDurableEffectsRegistered();
        await WaitBoundedAsync(barrier.WaitForQuiescenceAsync,token).ConfigureAwait(false);
    }
    async ValueTask WaitBoundedAsync(Func<CancellationToken,Task> start,CancellationToken token)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(physicalOwner.Profile.IoSeconds),physicalOwner.PhysicalTime);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token,physicalOwner.CleanupToken,deadline.Token);
        var wait=start(stop.Token);
        try{physicalOwner.TrackExpectedWait(wait);}catch{stop.Cancel();try{await wait.ConfigureAwait(false);}catch(OperationCanceledException){}throw;}
        try { await wait.ConfigureAwait(false);physicalOwner.Check(); }
        finally { stop.Cancel();if(!wait.IsCompleted)try { await wait.ConfigureAwait(false); }catch(OperationCanceledException){} }
    }
    ValueTask IFinancialOriginalDeferredWorkOwner.JoinActualObservedCurrentFrameAsync(SnapshotFinancialClock actualClock,AttemptSupervisor originalOwner,CancellationToken token)
    {RequireOriginalOwner(actualClock,originalOwner);return JoinCurrentFrameChildrenAsync(token);}
    public void RequireOriginalOwner(SnapshotFinancialClock actualClock,AttemptSupervisor actualOwner)
    {
        if(!ReferenceEquals(actualClock,clock)||!ReferenceEquals(actualOwner,physicalOwner))throw new InvalidDataException("FINANCIAL.CAUSAL.ORIGINAL_OWNER_REQUIRED");
        physicalOwner.Check();
    }
    public sealed record Usage(Guid FrameId,int DefaultReceiptLimit,int FrameReceiptLimit,int RetainedPublications,int RetainedEffects,int RetainedDeferred,
        int SettledReceipts,int PendingReceipts,int PeakRetainedReceipts,int PeakPendingCausalWork,long CurrentPendingCausalWork);
    public Usage CaptureUsage()
    {
        lock(sync)
        {
            var settled=publications.Values.Count(value=>value.Settled)+effects.Values.Count(value=>value.Settled)+deferred.Count(value=>value.Settled);
            return new(activeFrame,maximumMessages,frameMaximumMessages,publications.Count,effects.Count,deferred.Count,settled,
                publications.Count+effects.Count+deferred.Count-settled,peakRetained,peakPending,barrier.OutstandingCount);
        }
    }
    public void ConfigureFrameReceiptLimit(FinancialCausalBarrier.Work frame,int limit)
    {
        frame.RequireOwner(barrier);
        lock(sync)
        {
            if(clock.ReplayFrameId!=frame.FrameId||activeFrame!=frame.FrameId||frameBudgetConfigured
                ||publications.Count+effects.Count+deferred.Count!=0||limit is <1 or >100_000||limit>physicalOwner.Profile.QueueItems)
                throw new InvalidOperationException("REPLAY.FRAME_RECEIPT_BUDGET_NOT_ADMITTED");
            frameMaximumMessages=limit;frameBudgetConfigured=true;
        }
    }

    public void RequireFrames() { lock (sync) { required = true; origins.RequireFrames(); } }
    internal bool RequiresFrames { get { lock (sync) return required; } }

    /// <summary>Captures pending identities only. Payloads, wire data and secret
    /// configuration are not retained or emitted, and no receipt is completed.</summary>
    public ReplayPendingWorkSnapshot CapturePendingWork(int maximumItems = 16)
    {
        if(maximumItems is <1 or >64)throw new ArgumentOutOfRangeException(nameof(maximumItems));
        lock(sync)
        {
            var items=new List<ReplayPendingWorkItem>(maximumItems);var count=0;
            void Add(string kind,MessageOrigin origin,string owner,string stage)
            {
                count++;
                if(items.Count<maximumItems)items.Add(new(kind,origin.ReplayMessageId!.Value,
                    owner.Length>256?owner[..256]:owner,stage));
            }
            foreach(var value in publications.Values)
            {
                if(!value.Published)Add("Publication",value.Origin,value.Source,"AwaitingSendAcknowledgement");
                if(value.Arrival is not null&&!value.Admitted)Add("Publication",value.Origin,value.Source,"AwaitingArrivalAdmission");
                foreach(var delivery in value.Deliveries)
                    if(!delivery.Value.Completed)Add("Delivery",value.Origin,delivery.Key,"AwaitingHandlerSettlementAndCleanup");
            }
            foreach(var value in effects.Values)
                if(!value.Settled)Add("Effect",value.Origin,value.Id,value.Committed?"CommittedAwaitingDispatch":"AwaitingCommitOrRollback");
            foreach(var value in deferred)
                if(!value.Settled)Add("Deferred",value.Origin,value.Owner,value.Failed?"FailedUnfinished":value.Admitted?"AdmittedAwaitingCompletion":"AwaitingAdmissionOrRejection");
            return new(1,identity,activeFrame,barrier.OutstandingCount,count,count>items.Count,items);
        }
    }

    /// <summary>Verifies the exact run owners before composing a worker range.</summary>
    public void RequireBinding(SnapshotFinancialClock expectedClock, FinancialCausalBarrier expectedBarrier)
    {
        if (!ReferenceEquals(clock, expectedClock) || !ReferenceEquals(barrier, expectedBarrier))
            throw new InvalidOperationException("REPLAY.CAUSAL_REGISTRY_BINDING_MISMATCH");
    }

    internal void RequireClock(SnapshotFinancialClock expectedClock)
    {
        if (!ReferenceEquals(clock, expectedClock))
            throw new InvalidOperationException("REPLAY.CAUSAL_REGISTRY_BINDING_MISMATCH");
    }

    /// <summary>Called by the serialized coordinator before releasing a source/timer frame.</summary>
    public IDisposable EnterRoot(FinancialCausalBarrier.Work root)
    {
        ArgumentNullException.ThrowIfNull(root); root.RequireOwner(barrier);
        lock (sync)
        {
            barrier.RequireFrame(identity, root.FrameId);
            if (activeFrame != root.FrameId)
            {
                if (publications.Values.Any(value => !value.Settled) || effects.Values.Any(value => !value.Settled) || deferred.Any(value => !value.Settled))
                    throw new InvalidOperationException("REPLAY.PREVIOUS_FRAME_EFFECTS_UNSETTLED");
                publications.Clear(); effects.Clear(); deferred.Clear(); activeFrame = root.FrameId;
                frameMaximumMessages=maximumMessages;frameBudgetConfigured=false;peakRetained=peakPending=0;
            }
            var clockScope = clock.EnterReplayFrame(identity.RunId, clock.Generation!.Value, root.FrameId);
            try { return new Combined(clockScope, EnterContext(root)); }
            catch { clockScope.Dispose(); throw; }
        }
    }

    public IReplayPublicationWork? PreparePublication(MessageOrigin? origin, ActorSubject source, string wireSha256)
    {
        lock (sync)
        {
            if (!Validate(origin)) return null;
            CheckHash(wireSha256); var parent = Parent();
            var key = origin!.ReplayMessageId!.Value;
            if (publications.TryGetValue(key, out var existing))
            { existing.Check(origin, source.ToString(), wireSha256); return existing; }
            CheckCapacity();
            var children = parent.RegisterChildren(identity, source.ActorType == ActorType.Notify ? 1 : 2);
            var work = children[0];
            var arrival = children.Length == 1 ? null : children[1];
            var value = new Publication(this, origin, source.ToString(), wireSha256, work, arrival);
            publications.Add(key, value);ObserveUsage();return value;
        }
    }

    public IReplayArrivalWork? AdmitPublication(MessageOrigin? origin, ActorSubject source, string wireSha256,
        IReadOnlyList<ActorSubject> destinations)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        lock (sync)
        {
            if (!Validate(origin)) return null;
            CheckHash(wireSha256);
            if (destinations.Count > maximumDestinations) throw new InvalidOperationException("REPLAY.DESTINATION_CAPACITY_EXCEEDED");
            if (!publications.TryGetValue(origin!.ReplayMessageId!.Value, out var value)) throw new InvalidOperationException("REPLAY.PUBLICATION_NOT_REGISTERED");
            value.Check(origin, source.ToString(), wireSha256);
            if (value.Arrival is null) throw new InvalidOperationException("REPLAY.PRESENTATION_PUBLICATION_HAS_NO_ACTOR_ADMISSION");
            var targets = destinations.Select(destination => destination.ToString()).Order(StringComparer.Ordinal).ToArray();
            if (targets.Distinct(StringComparer.Ordinal).Count() != targets.Length) throw new InvalidDataException("REPLAY.DESTINATION_DUPLICATED");
            if (value.Destinations is not null)
            {
                if (!value.Destinations.SequenceEqual(targets, StringComparer.Ordinal)) throw new InvalidOperationException("REPLAY.RETRY_DESTINATIONS_CHANGED");
                value.ConfirmPublished(); // Exact receiving-side proof also resolves an uncertain send acknowledgement.
                return value;
            }
            var work = value.Arrival.RegisterChildren(identity, targets.Length);
            for (var index = 0; index < targets.Length; index++) value.Deliveries.Add(targets[index], new(work[index]));
            value.Destinations = targets;
            value.ConfirmPublished();
            return value;
        }
    }

    public IDisposable? Enter(IActorMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var scope = origins.Enter(message);
        if (scope is null) return null;
        try
        {
            lock (sync)
            {
                var delivery = DeliveryFor(message);
                return delivery.Completed
                    ? new CompletedDelivery(scope, EnterContext(null))
                    : new Combined(scope, EnterContext(delivery.Work));
            }
        }
        catch { scope.Dispose(); throw; }
    }

    public IDisposable? EnterBatch(IReadOnlyList<IActorMessage> messages)
    {
        var scope = origins.EnterBatch(messages);
        if (scope is null) return null;
        try
        {
            lock (sync)
            {
                var deliveries = messages.Select(DeliveryFor).ToArray();
                if (deliveries.All(delivery => delivery.Completed))
                    return new CompletedDelivery(scope, EnterContext(null));
                var first = Array.FindIndex(deliveries, delivery => !delivery.Completed);
                var contextScope = EnterContext(deliveries[first].Work);
                if (deliveries.Any(delivery => delivery.Completed))
                    return new PendingBatch(scope, contextScope,
                        messages.Where((_, index) => !deliveries[index].Completed).ToArray());
                return new Combined(scope, contextScope);
            }
        }
        catch { scope.Dispose(); throw; }
    }

    public void CompleteProcessing(IActorMessage message, bool succeeded)
    {
        lock (sync)
        {
            if (!Validate(message.Origin)) return;
            var delivery = DeliveryFor(message);
            if (!succeeded || delivery.Completed) return;
            delivery.Work.CompleteAfterDurableEffectsRegistered(); delivery.Completed = true;
        }
    }

    public IReplayStagedEffect? PrepareEffect(MessageOrigin? origin, string effectId, string payloadSha256)
    {
        lock (sync)
        {
            if (!Validate(origin)) return null;
            CheckHash(payloadSha256); CheckEffectId(effectId); var parent = Parent();
            var key = (origin!.ReplayMessageId!.Value, effectId);
            if (effects.TryGetValue(key, out var previous))
            { previous.Check(origin, effectId, payloadSha256); if (previous.RolledBack) throw new InvalidOperationException("REPLAY.ROLLED_BACK_EFFECT_ID_REUSED"); return previous; }
            CheckCapacity();
            var effect = new Effect(this, origin, effectId, payloadSha256, parent.RegisterChild(identity));
            effects.Add(key, effect);ObserveUsage();return effect;
        }
    }

    public IReplayDeferredWork? RegisterDeferredWork(MessageOrigin? origin, string owner)
    {
        lock (sync)
        {
            if (!Validate(origin)) return null;
            CheckEffectId(owner); CheckCapacity();
            var value = new Deferred(this, origin!, owner, Parent().RegisterChild(identity));
            deferred.Add(value);ObserveUsage();return value;
        }
    }

    sealed class Deferred(FinancialCausalWorkRegistry registry, MessageOrigin origin, string owner, FinancialCausalBarrier.Work work) : IReplayDeferredWork
    {
        bool admitted;
        bool failed;
        internal MessageOrigin Origin=>origin;
        internal string Owner=>owner;
        internal bool Admitted=>admitted;
        internal bool Failed=>failed;
        internal bool Settled { get; private set; }
        public void ConfirmAdmitted()
        {
            lock (registry.sync)
            {
                if (Settled && !admitted) throw new InvalidOperationException("REPLAY.DEFERRED_WORK_REJECTED");
                admitted = true;
            }
        }
        public void RejectBeforeAdmission()
        {
            lock (registry.sync)
            {
                if (admitted) throw new InvalidOperationException("REPLAY.DEFERRED_WORK_ALREADY_ADMITTED");
                if (Settled) return;
                work.CompleteAfterDurableEffectsRegistered(); Settled = true;
            }
        }
        public IDisposable EnterProcessingContext()
        {
            lock (registry.sync)
            {
                registry.Validate(origin); work.RequireActive(registry.identity);
                if (Settled) throw new InvalidOperationException("REPLAY.DEFERRED_WORK_COMPLETED");
                admitted = true;
                var scope = registry.clock.EnterReplayFrame(registry.identity.RunId, registry.clock.Generation!.Value, work.FrameId);
                try { return new Combined(scope, registry.EnterContext(work)); }
                catch { scope.Dispose(); throw; }
            }
        }
        public void ReportFailure(Exception error)
        {
            ArgumentNullException.ThrowIfNull(error);
            lock (registry.sync)
            {
                if (Settled) throw new InvalidOperationException("REPLAY.DEFERRED_WORK_COMPLETED");
                failed = true;
                work.ReportFailure(new InvalidOperationException(
                    $"REPLAY.DEFERRED_WORK_FAILED; Owner={owner}; RunId={origin.RunId}; Generation={origin.Generation}; FrameId={origin.ReplayFrameId}; MessageId={origin.ReplayMessageId}", error));
            }
        }
        public void ConfirmCompleted()
        {
            lock (registry.sync)
            {
                if (failed) throw new InvalidOperationException("REPLAY.FAILED_WORK_CANNOT_COMPLETE");
                if (!admitted) throw new InvalidOperationException("REPLAY.DEFERRED_WORK_NOT_ADMITTED");
                if (Settled) return;
                work.CompleteAfterDurableEffectsRegistered(); Settled = true;
            }
        }
    }

    /// <summary>The caller has read the exact committed outbox row from its owning
    /// store. This can close the commit-notification race, but cannot invent a stage.</summary>
    public IReplayStagedEffect? ClaimCommittedEffect(MessageOrigin? origin, string effectId, string payloadSha256)
    {
        lock (sync)
        {
            if (!Validate(origin)) return null;
            CheckHash(payloadSha256); CheckEffectId(effectId);
            if (!effects.TryGetValue((origin!.ReplayMessageId!.Value, effectId), out var effect))
                throw new InvalidOperationException("REPLAY.COMMITTED_EFFECT_NOT_REGISTERED");
            effect.Check(origin, effectId, payloadSha256); effect.ConfirmCommitted(); return effect;
        }
    }

    Delivery DeliveryFor(IActorMessage message)
    {
        var origin = message.Origin ?? throw new InvalidDataException("REPLAY.MESSAGE_ORIGIN_FRAME_MISSING");
        if (!Validate(origin) || !publications.TryGetValue(origin.ReplayMessageId!.Value, out var value) ||
            !value.Deliveries.TryGetValue(message.Subject.ToString(), out var delivery))
            throw new InvalidOperationException("REPLAY.DELIVERY_NOT_ADMITTED");
        if (value.Origin != origin) throw new InvalidOperationException("REPLAY.MESSAGE_ORIGIN_CHANGED");
        return delivery;
    }

    bool Validate(MessageOrigin? origin)
    {
        if (origin?.ReplayFrameId is not { } frame)
        {
            if (required || context.Value is not null) throw new InvalidDataException("REPLAY.MESSAGE_ORIGIN_FRAME_MISSING");
            return false;
        }
        if (origin.RunId != identity.RunId || origin.Generation != clock.Generation!.Value ||
            origin.ClockDomainId != clock.ClockDomainId || origin.ReplayMessageId is null || frame != activeFrame)
            throw new InvalidOperationException("REPLAY.GENERATION_OR_FRAME_FENCED");
        barrier.RequireFrame(identity, frame); return true;
    }
    void CheckCapacity()
    { if (publications.Count + effects.Count + deferred.Count >= frameMaximumMessages) throw new InvalidOperationException("REPLAY.MESSAGE_WORK_CAPACITY_EXCEEDED"); }
    void ObserveUsage()
    {peakRetained=Math.Max(peakRetained,publications.Count+effects.Count+deferred.Count);peakPending=Math.Max(peakPending,checked((int)barrier.OutstandingCount));}
    static void CheckHash(string hash)
    { if (hash is not { Length: 64 } || !hash.All(char.IsAsciiHexDigitLower)) throw new ArgumentException("An exact lowercase SHA-256 is required.", nameof(hash)); }
    static void CheckEffectId(string id)
    { if (string.IsNullOrWhiteSpace(id) || id.Length > 2048) throw new ArgumentException("A bounded durable effect identity is required.", nameof(id)); }
    FinancialCausalBarrier.Work Parent()
    {
        var current = context.Value ?? throw new InvalidOperationException("REPLAY.CAUSAL_PARENT_MISSING");
        current.RequireActive();
        var work = current.Work ?? throw new InvalidOperationException("REPLAY.COMPLETED_DELIVERY_CANNOT_CREATE_WORK");
        work.RequireOwner(barrier); return work;
    }
    IDisposable EnterContext(FinancialCausalBarrier.Work? work)
    { var current = new Context(this, context.Value, work); context.Value = current; return current; }

    sealed class Context(FinancialCausalWorkRegistry owner, Context? previous, FinancialCausalBarrier.Work? work) : IDisposable
    {
        int disposed;
        internal FinancialCausalBarrier.Work? Work => work;
        internal void RequireActive() { if (Volatile.Read(ref disposed) != 0) throw new InvalidOperationException("REPLAY.CAUSAL_CONTEXT_EXPIRED"); }
        public void Dispose()
        {
            if (Volatile.Read(ref disposed) != 0) return;
            if (!ReferenceEquals(owner.context.Value, this)) throw new InvalidOperationException("REPLAY.CAUSAL_CONTEXT_DISPOSE_OUT_OF_ORDER");
            Interlocked.Exchange(ref disposed, 1); owner.context.Value = previous;
        }
    }
    sealed class Combined(IDisposable clockScope, IDisposable workScope) : IDisposable
    { public void Dispose() { try { workScope.Dispose(); } finally { clockScope.Dispose(); } } }
    sealed class CompletedDelivery(IDisposable clockScope, IDisposable workScope) : IActorCompletedDeliveryScope
    { public void Dispose() { try { workScope.Dispose(); } finally { clockScope.Dispose(); } } }
    sealed class PendingBatch(IDisposable clockScope, IDisposable workScope, IReadOnlyList<IActorMessage> pending) : IActorPendingDeliveryBatchScope
    {
        public IReadOnlyList<IActorMessage> PendingMessages => pending;
        public void Dispose() { try { workScope.Dispose(); } finally { clockScope.Dispose(); } }
    }
    sealed class Delivery(FinancialCausalBarrier.Work work) { internal readonly FinancialCausalBarrier.Work Work = work; internal bool Completed; }

    sealed class Publication(FinancialCausalWorkRegistry owner, MessageOrigin origin, string source, string hash,
        FinancialCausalBarrier.Work work, FinancialCausalBarrier.Work? arrival) : IReplayPublicationWork, IReplayArrivalWork
    {
        internal readonly MessageOrigin Origin = origin;
        internal readonly FinancialCausalBarrier.Work? Arrival = arrival;
        internal readonly Dictionary<string, Delivery> Deliveries = new(StringComparer.Ordinal);
        internal string[]? Destinations;
        bool published, admitted;
        internal string Source=>source;
        internal bool Published=>published;
        internal bool Admitted=>admitted;
        internal bool Settled => published && (Arrival is null || admitted) && Deliveries.Values.All(value => value.Completed);
        internal void Check(MessageOrigin other, string target, string checksum)
        { if (other != Origin || target != source || checksum != hash) throw new InvalidOperationException("REPLAY.PUBLICATION_IDENTITY_CHANGED"); }
        public void ConfirmPublished()
        { lock (owner.sync) { owner.Validate(Origin); if (published) return; work.CompleteAfterDurableEffectsRegistered(); published = true; } }
        public void ConfirmAdmitted()
        {
            lock (owner.sync)
            {
                owner.Validate(Origin); if (admitted) return;
                if (Arrival is null || Destinations is null) throw new InvalidOperationException("REPLAY.DELIVERIES_NOT_REGISTERED");
                Arrival.CompleteAfterDurableEffectsRegistered(); admitted = true;
            }
        }
    }

    sealed class Effect(FinancialCausalWorkRegistry owner, MessageOrigin origin, string id, string hash,
        FinancialCausalBarrier.Work work) : IReplayStagedEffect
    {
        bool committed, dispatched;
        internal MessageOrigin Origin=>origin;
        internal string Id=>id;
        internal bool Committed=>committed;
        internal bool RolledBack;
        internal bool Settled => dispatched || RolledBack;
        internal void Check(MessageOrigin other, string key, string checksum)
        { if (origin != other || id != key || hash != checksum) throw new InvalidOperationException("REPLAY.EFFECT_IDENTITY_CHANGED"); }
        public void ConfirmCommitted()
        { lock (owner.sync) { owner.Validate(origin); if (RolledBack) throw new InvalidOperationException("REPLAY.EFFECT_ALREADY_ROLLED_BACK"); committed = true; } }
        public void ConfirmRolledBack()
        {
            lock (owner.sync)
            {
                owner.Validate(origin); if (RolledBack) return;
                if (committed || dispatched) throw new InvalidOperationException("REPLAY.COMMITTED_EFFECT_CANNOT_BE_ROLLED_BACK");
                work.CompleteAfterDurableEffectsRegistered(); RolledBack = true;
            }
        }
        public IDisposable EnterDispatchContext()
        {
            lock (owner.sync)
            {
                owner.Validate(origin);
                if (!committed || dispatched || RolledBack) throw new InvalidOperationException("REPLAY.EFFECT_NOT_DISPATCHABLE");
                work.RequireActive(owner.identity);
                var clockScope = owner.clock.EnterReplayFrame(origin.RunId!.Value, origin.Generation!.Value, origin.ReplayFrameId!.Value);
                try { return new Combined(clockScope, owner.EnterContext(work)); }
                catch { clockScope.Dispose(); throw; }
            }
        }
        public void ConfirmDispatched()
        {
            lock (owner.sync)
            {
                owner.Validate(origin); if (dispatched) return;
                if (!committed || RolledBack) throw new InvalidOperationException("REPLAY.EFFECT_NOT_COMMITTED");
                work.CompleteAfterDurableEffectsRegistered(); dispatched = true;
            }
        }
    }
}
