using System.Collections.Concurrent;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Extensions;

using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.EventModelActor;

/// <summary>
/// Owns the entity mailboxes for one actor and publishes each non-empty mailbox to the shared actor scheduler once.
/// </summary>
public sealed class ActorThreadQueues(
    IActorSupervisor supervisor,
    int maxRetainedIdleQueues = ActorAdmissionOptions.ExistingRetainedIdleMailboxesPerActor,
    ActorAdmissionController? admissionController = null,
    ActorMetricsStore? metrics = null,
    long initialGeneration = 1) : IActorThreadQueues
{
    readonly IActorSupervisor _supervisor = IsArgumentNull.Set(supervisor);
    readonly ActorAdmissionController _admissionController =
        admissionController ?? ActorAdmissionController.Disabled;
    readonly int _maxRetainedIdleQueues = maxRetainedIdleQueues >= 0
        ? maxRetainedIdleQueues
        : throw new ArgumentOutOfRangeException(nameof(maxRetainedIdleQueues));
    readonly ActorMetricsStore? _metrics = metrics;
    readonly ConcurrentDictionary<ActorThreadId, IActorThreadQueue> _threadQueues = new();
    readonly ConcurrentDictionary<ActorThreadId, byte> _paused = new();
    readonly ConcurrentDictionary<ActorThreadId, long> _generations = new();

    // Count before publication so a concurrent release cannot miss a newly published queue.
    // Pending additions/removals can temporarily overestimate retention; Count remains exact for diagnostics.
    int _publishedOrPendingQueues;
    int _accepting = 1;

    public int Count => _threadQueues.Count;
    /// <summary>Gets the highest generation retained by this actor, including retired entity queues.</summary>
    public long MaximumGeneration => Math.Max(initialGeneration, _generations.Values.DefaultIfEmpty(initialGeneration).Max());
    public bool IsAccepting => Volatile.Read(ref _accepting) != 0;

    public bool Write(IActorMessage message)
        
    {
        ArgumentNullException.ThrowIfNull(message);
        return Write(message, message.Subject);
    }

    public bool Write(
        IActorMessage message,
        ActorSubject subject,
        CancellationToken cancellationToken = default)
        => TryAdmit(message, subject, cancellationToken).Accepted;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the ordered actor lifecycle state machine in one method so cancellation, commit, acknowledgement and cleanup ordering can be audited together.")]
    public ActorAdmissionResult TryAdmit(
        IActorMessage message,
        ActorSubject subject,
        CancellationToken cancellationToken = default)
    {
        IsArgumentNull.Check(message);
        var threadId = subject.ThreadId;
        if (!IsAdmissionOpen(threadId))
        {
            RecordRejected(threadId, ActorAdmissionReason.Stopping, subject.Verb);
            return ActorAdmissionResult.Rejected(ActorAdmissionReason.Stopping);
        }
        // Complete disposable snapshots use their own fixed slot budget, not the shared durable traffic budget.
        var charge = default(ActorAdmissionCharge);
        var admission = (message is IRealtimeBrokerDelivery || LatestOptionSnapshotQueue.IsDisposable(message, subject)) ? ActorAdmissionResult.AcceptedResult
            : _admissionController.TryReserve(message, threadId.ActorType, out charge);
        if (!admission.Accepted)
        {
            RecordRejected(threadId, admission.Reason, subject.Verb);
            return admission;
        }

        var reservationOwned = true;
        try
        {
            var scheduler = _supervisor.ThreadPool as ActorThreadPoolV2;
            IActorThread? thread = null;
            if (scheduler is null)
                thread = _supervisor.GetThread(threadId);
            else
                scheduler.ValidateAdmission(threadId, default);
            while (true)
            {
                var queue = GetThreadQueue(threadId);
                if (queue is not IScheduledActorThreadQueue scheduled)
                    throw CreateQueueConfigurationException(queue);

                var result = scheduled.TryWriteReserved(message, charge, cancellationToken);
                if (result.Reason == ActorAdmissionReason.MailboxRetired
                    || result.Reason == ActorAdmissionReason.Stopping
                    && (!_threadQueues.TryGetValue(threadId, out var current)
                        || !ReferenceEquals(current, queue)))
                {
                    RemoveRetired(threadId, queue);
                    continue;
                }

                if (result.Accepted)
                {
                    reservationOwned = false;
                    var acceptedMetrics=_metrics?.GetOrRegister(threadId,queue);
                    for(var logical=0;logical<(message is IRealtimeBrokerBatch group?Math.Clamp(group.Messages.Count,1,64):1);logical++)acceptedMetrics?.RecordAccepted();
                    if (scheduled.TrySchedule())
                    {
                        if (scheduler is null)
                            thread!.SignalMessageAvailable(threadId);
                        else
                            scheduler.SignalMailbox(threadId);
                    }
                    return result;
                }

                _admissionController.Release(charge);
                reservationOwned = false;
                RecordRejected(threadId, result.Reason, subject.Verb);
                return result;
            }
        }
        finally
        {
            if (reservationOwned)
                _admissionController.Release(charge);
        }
    }

    public ValueTask<bool> WriteAsync(
        IActorMessage message,
        CancellationToken cancellationToken = default)
        
    {
        ArgumentNullException.ThrowIfNull(message);
        return WriteAsync(message, message.Subject, cancellationToken);
    }

    public ValueTask<bool> WriteAsync(
        IActorMessage message,
        ActorSubject subject,
        CancellationToken cancellationToken = default)
    {
        var pending = TryAdmitAsync(message, subject, cancellationToken);
        if (pending.IsCompletedSuccessfully)
            return ValueTask.FromResult(pending.Result.Accepted);
        return AwaitBooleanResult(pending);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the ordered actor lifecycle state machine in one method so cancellation, commit, acknowledgement and cleanup ordering can be audited together.")]
    public async ValueTask<ActorAdmissionResult> TryAdmitAsync(
        IActorMessage message,
        ActorSubject subject,
        CancellationToken cancellationToken = default)
    {
        IsArgumentNull.Check(message);
        var threadId = subject.ThreadId;
        if (!IsAdmissionOpen(threadId))
        {
            RecordRejected(threadId, ActorAdmissionReason.Stopping, subject.Verb);
            return ActorAdmissionResult.Rejected(ActorAdmissionReason.Stopping);
        }
        var charge = default(ActorAdmissionCharge);
        var admission = (message is IRealtimeBrokerDelivery || LatestOptionSnapshotQueue.IsDisposable(message, subject)) ? ActorAdmissionResult.AcceptedResult
            : _admissionController.TryReserve(message, threadId.ActorType, out charge);
        if (!admission.Accepted)
        {
            RecordRejected(threadId, admission.Reason, subject.Verb);
            return admission;
        }

        var reservationOwned = true;
        try
        {
            var scheduler = _supervisor.ThreadPool as ActorThreadPoolV2;
            IActorThread? thread = null;
            if (scheduler is null)
                thread = await _supervisor.GetThreadAsync(threadId, cancellationToken).ConfigureAwait(false);
            else
                scheduler.ValidateAdmission(threadId, cancellationToken);
            while (true)
            {
                var queue = GetThreadQueue(threadId);
                if (queue is not IScheduledActorThreadQueue scheduled)
                    throw CreateQueueConfigurationException(queue);

                var result = await scheduled
                    .TryWriteReservedAsync(message, charge, cancellationToken)
                    .ConfigureAwait(false);
                if (result.Reason == ActorAdmissionReason.MailboxRetired
                    || result.Reason == ActorAdmissionReason.Stopping
                    && (!_threadQueues.TryGetValue(threadId, out var current)
                        || !ReferenceEquals(current, queue)))
                {
                    RemoveRetired(threadId, queue);
                    continue;
                }

                if (result.Accepted)
                {
                    reservationOwned = false;
                    var acceptedMetrics=_metrics?.GetOrRegister(threadId,queue);
                    for(var logical=0;logical<(message is IRealtimeBrokerBatch group?Math.Clamp(group.Messages.Count,1,64):1);logical++)acceptedMetrics?.RecordAccepted();
                    if (scheduled.TrySchedule())
                    {
                        if (scheduler is null)
                            thread!.SignalMessageAvailable(threadId);
                        else
                            scheduler.SignalMailbox(threadId);
                    }
                    return result;
                }

                _admissionController.Release(charge);
                reservationOwned = false;
                RecordRejected(threadId, result.Reason, subject.Verb);
                return result;
            }
        }
        finally
        {
            if (reservationOwned)
                _admissionController.Release(charge);
        }
    }

    static async ValueTask<bool> AwaitBooleanResult(ValueTask<ActorAdmissionResult> pending)
        => (await pending.ConfigureAwait(false)).Accepted;

    public IActorThreadQueue GetThreadQueue(ActorThreadId threadId)
    {
        while (true)
        {
            if (_threadQueues.TryGetValue(threadId, out var existing))
            {
                if (existing is not IScheduledActorThreadQueue scheduled || !scheduled.IsRetired)
                    return existing;
                RemoveRetired(threadId, existing);
            }

            var brokerOwned = threadId.ActorType == ActorType.Realtime && _supervisor.Container?.Resolve<IRealtimePublicationCapture>()?.Enabled == true;
            var created = brokerOwned ? new ActorThreadQueueV2(1) : LatestOptionSnapshotQueue.Applies(threadId)
                ? new LatestOptionSnapshotQueue(_admissionController) : _supervisor.Container.Resolve<IActorThreadQueue>();
            created.SetId(threadId);
            created.Start();
            Interlocked.Increment(ref _publishedOrPendingQueues);
            if (_threadQueues.TryAdd(threadId, created))
            {
                var generation = _generations.TryGetValue(threadId, out var restartedGeneration)
                    ? restartedGeneration
                    : initialGeneration;
                _metrics?.RegisterMailbox(threadId, created, generation);
                return created;
            }
            Interlocked.Decrement(ref _publishedOrPendingQueues);
            created.Stop();
        }
    }

    public bool TryGetThreadQueue(ActorThreadId threadId, out IActorThreadQueue? queue)
        => _threadQueues.TryGetValue(threadId, out queue);

    public long GetGeneration(ActorThreadId threadId)
        => _generations.TryGetValue(threadId, out var generation) ? generation : initialGeneration;

    /// <summary>Discards accepted disposable realtime work after its owning actor generation has been retired.</summary>
    public void DiscardRealtimeWork()
    {
        PauseAdmission();
        foreach (var pair in _threadQueues)
        {
            if (pair.Key.ActorType != ActorType.Realtime)
                throw new InvalidOperationException("Durable actor work cannot be discarded.");
            pair.Value.Stop();
        }
    }

    public void PauseAdmission()
    {
        Volatile.Write(ref _accepting, 0);
        if (_metrics is not null)
            foreach (var pair in _threadQueues)
                _metrics.GetOrRegister(pair.Key, pair.Value).SetAdmission(false);
    }

    public async ValueTask RejectPendingBeforeActivationAsync(CancellationToken cancellationToken = default)
    {
        PauseAdmission();
        foreach (var pair in _threadQueues)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pair.Value is not IScheduledActorThreadQueue queue || !queue.TryClaimProcessing()) continue;
            try
            {
                while (queue.TryRead(out var message))
                {
                    try
                    {
                        if (message is IActorDeliveryCompletion delivery)
                            await delivery.CompleteDeliveryAsync(false).ConfigureAwait(false);
                    }
                    finally { message!.Dispose(); }
                }
                queue.CompleteDrain();
            }
            finally { queue.ReleaseProcessing(); }
        }
    }

    public void PauseAdmission(ActorThreadId threadId)
    {
        _paused[threadId] = 0;
        if (_metrics is not null && _threadQueues.TryGetValue(threadId, out var queue))
        {
            var mailbox = _metrics.GetOrRegister(threadId, queue);
            mailbox.SetAdmission(false);
            mailbox.SetLifecycle(ActorMailboxLifecycleState.Draining);
        }
    }

    public void ResumeAdmission()
    {
        Volatile.Write(ref _accepting, 1);
        if (_metrics is not null)
            foreach (var pair in _threadQueues)
                _metrics.GetOrRegister(pair.Key, pair.Value)
                    .SetAdmission(!_paused.ContainsKey(pair.Key));
    }

    public void ResumeAdmission(ActorThreadId threadId)
    {
        _paused.TryRemove(threadId, out _);
        if (_metrics is not null && _threadQueues.TryGetValue(threadId, out var queue))
        {
            var mailbox = _metrics.GetOrRegister(threadId, queue);
            mailbox.SetAdmission(true);
            mailbox.SetLifecycle(ActorMailboxLifecycleState.Running);
        }
    }
    public bool IsAdmissionOpen(ActorThreadId threadId)
        => IsAccepting && !_paused.ContainsKey(threadId);

    /// <summary>Preserves accepted work while preventing new admission after lifecycle failure.</summary>
    public void QuarantineAdmission(ActorThreadId threadId)
    {
        PauseAdmission(threadId);
        if (_metrics is not null && _threadQueues.TryGetValue(threadId, out var queue))
            _metrics.GetOrRegister(threadId, queue).SetLifecycle(ActorMailboxLifecycleState.Quarantined);
    }

    public async ValueTask<bool> WaitForIdleAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        var deadline = timeout == Timeout.InfiniteTimeSpan ? DateTime.MaxValue : DateTime.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The scheduler retains ownership across the last dequeue and the
            // handler/acknowledgement. Processing metrics are not a lifecycle
            // barrier: they may not yet be published in that handoff window.
            if (_threadQueues.Values.All(queue => queue.Count == 0
                    && queue is not IScheduledActorThreadQueue { IsScheduled: true })
                && (_metrics?.CaptureSnapshot().Mailboxes.All(mailbox => !mailbox.IsProcessing) ?? true))
                return true;
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask<bool> WaitForIdleAsync(
        ActorThreadId threadId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        var deadline = timeout == Timeout.InfiniteTimeSpan ? DateTime.MaxValue : DateTime.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var queued = _threadQueues.TryGetValue(threadId, out var queue) ? queue.Count : 0;
            var processing = _metrics?.TryGetMailboxSnapshot(threadId, out var snapshot) == true
                && snapshot?.IsProcessing == true;
            processing |= queue is IScheduledActorThreadQueue { IsScheduled: true };
            if (queued == 0 && !processing)
            {
                if (_metrics?.TryGetMailboxSnapshot(threadId, out _) == true
                    && _threadQueues.TryGetValue(threadId, out var idleQueue))
                    _metrics.GetOrRegister(threadId, idleQueue).SetLifecycle(ActorMailboxLifecycleState.Paused);
                return true;
            }
            if (DateTime.UtcNow >= deadline)
            {
                if (_metrics is not null && _threadQueues.TryGetValue(threadId, out var stalledQueue))
                    _metrics.GetOrRegister(threadId, stalledQueue).SetLifecycle(ActorMailboxLifecycleState.Quarantined);
                return false;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken).ConfigureAwait(false);
        }
    }

    public bool Retire(ActorThreadId threadId)
    {
        if (!_threadQueues.TryGetValue(threadId, out var queue))
            return true;
        if (queue.Count != 0)
            return false;
        if (queue is IScheduledActorThreadQueue scheduled && !scheduled.TryRetire())
            return false;
        if (!((ICollection<KeyValuePair<ActorThreadId, IActorThreadQueue>>)_threadQueues)
            .Remove(new(threadId, queue)))
            return false;
        Interlocked.Decrement(ref _publishedOrPendingQueues);
        _generations.AddOrUpdate(threadId, initialGeneration + 1, static (_, generation) => generation + 1);
        if (_metrics is not null)
            _metrics.GetOrRegister(threadId, queue).SetLifecycle(ActorMailboxLifecycleState.Retired);
        _metrics?.RemoveMailbox(threadId, queue);
        queue.Stop();
        return true;
    }

    public void ReleaseThreadQueue(ActorThreadId threadId)
    {
        // Keep the normal actor working set warm. Beyond the bound, newly idle high-cardinality mailboxes are
        // retired immediately so memory remains bounded without allocating a timer or an eviction task per actor.
        if (Volatile.Read(ref _publishedOrPendingQueues) <= _maxRetainedIdleQueues)
            return;

        if (!_threadQueues.TryGetValue(threadId, out var queue))
            return;

        if (queue is IScheduledActorThreadQueue scheduled && !scheduled.TryRetire())
            return;
        if (queue is not IScheduledActorThreadQueue && queue.Count != 0)
            return;

        if (((ICollection<KeyValuePair<ActorThreadId, IActorThreadQueue>>)_threadQueues)
            .Remove(new KeyValuePair<ActorThreadId, IActorThreadQueue>(threadId, queue)))
        {
            Interlocked.Decrement(ref _publishedOrPendingQueues);
            _metrics?.RemoveMailbox(threadId, queue);
            queue.Stop();
        }
    }

    void RemoveRetired(ActorThreadId threadId, IActorThreadQueue queue)
    {
        if (queue is not IScheduledActorThreadQueue { IsRetired: true })
            return;

        if (((ICollection<KeyValuePair<ActorThreadId, IActorThreadQueue>>)_threadQueues)
            .Remove(new KeyValuePair<ActorThreadId, IActorThreadQueue>(threadId, queue)))
        {
            Interlocked.Decrement(ref _publishedOrPendingQueues);
            _metrics?.RemoveMailbox(threadId, queue);
            queue.Stop();
        }
    }

    void RecordRejected(ActorThreadId threadId, ActorAdmissionReason reason, string verb)
    {
        if (_metrics is null || !_threadQueues.TryGetValue(threadId, out var queue))
            return;
        _metrics.GetOrRegister(threadId, queue).RecordRejected(reason, verb);
    }

    static InvalidOperationException CreateQueueConfigurationException(IActorThreadQueue queue)
        => new(
            $"{nameof(ActorThreadPoolV2)} requires an {nameof(ActorThreadQueueV2)} mailbox, "
            + $"but the container resolved {queue.GetType().FullName}.");
}
