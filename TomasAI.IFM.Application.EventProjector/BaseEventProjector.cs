using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;

namespace TomasAI.IFM.Application.EventProjector;

/// <summary>
/// Provides common event-projector behavior for a specific command actor type.
/// </summary>
/// <typeparam name="TActor">
/// The command actor type associated with the projection.
/// </typeparam>
/// <param name="logger">
/// The logger used by the projector for operational and diagnostic messages.
/// </param>
/// <remarks>
/// The base implementation owns both delivery lanes. Descriptors use the durable process/replay queue by default;
/// descriptors that explicitly opt out run once through a bounded process-local queue.
/// </remarks>
public abstract class BaseEventProjector<TActor>(
    IDurableReplayQueue durableReplayQueue,
    IEventSourceActorDbContext dbEventSource,
    ILogger logger,
    EventProjectorReliabilityOptions? reliabilityOptions = null) : IEventProjector<TActor>, IEventProjectorReadiness, ISupervisorProjectorMetricsSource, ISupervisorProjectionContractSource, IAsyncDisposable
    where TActor : ICommandActor<TActor>
{
    readonly EventProjectorReliabilityOptions _reliabilityOptions =
        (reliabilityOptions ?? new EventProjectorReliabilityOptions()).Validate();
    readonly System.Threading.Lock _descriptorLock = new();
    FrozenDictionary<Type, EventProjectionDescriptor>? _descriptorMap;
    EventProjectorExecutionEngine? _executionEngine;
    EventProjectorOutboxDispatcher? _outboxDispatcher;
    ActorSystemBootstrap? processingBootstrap;
    string processingOwner = string.Empty;
    CancellationTokenSource? processingStop;
    EventProjectorMetricsObserver? _metricsObserver;
    EventProjectorTransientQueue? _transientQueue;
    static readonly ConcurrentDictionary<Type, Func<ICommandActorContext, IEvent, CancellationToken, ValueTask>>
        EventPublishers = new();
    ICommandActorContext? _context;
    EventProjectorReadinessSnapshot _readiness = new(
        string.Empty,
        false,
        0,
        0,
        DateTimeOffset.MinValue);

    /// <summary>Releases workers after their owning actor has stopped.</summary>
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_transientQueue is not null) await _transientQueue.DisposeAsync().ConfigureAwait(false);
        if (_outboxDispatcher is not null) await _outboxDispatcher.DisposeAsync().ConfigureAwait(false);
        if (_metricsObserver is not null) await _metricsObserver.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    public abstract string ActorName { get; }
    public abstract string ProjectorName { get; }
    /// <summary>Keep fresh committed effects independent of a historical recovery transport backlog.</summary>
    protected virtual bool SeparateCommittedDelivery => false;
    protected virtual bool HasTransientCommittedEvents => false;
    protected virtual bool RequiresDurableDelivery(IEvent source) => true;
    protected virtual bool DropTransientDeliveryWhenFull => false;
    string CommittedQueueName => SeparateCommittedDelivery ? ProjectorName + "_Committed" : ProjectorName;
    public abstract string DurableProcessQueueName { get; }
    public abstract string DurableReplayQueueName { get; }
    public string SupervisorProjectorKey => $"{ActorName}:{ProjectorName}";

    public SupervisorProjectorSnapshot CaptureSupervisorSnapshot()
    {
        var readiness = Readiness;
        var metrics = EventProjectorMetrics.CaptureSnapshot(ProjectorName);
        return new(
            ActorName,
            ProjectorName,
            DurableProcessQueueName,
            DurableReplayQueueName,
            readiness.IsReady,
            readiness.RecoveryEventsDiscovered,
            readiness.RecoveryEventsQueued,
            readiness.UpdatedAtUtc.UtcDateTime,
            readiness.FailureReason,
            metrics.PendingCount,
            metrics.OldestPendingAgeSeconds,
            metrics.BlockedCount,
            metrics.TerminalFailedCount,
            metrics.ExpiredLeaseCount,
            metrics.OutboxPendingCount,
            metrics.OldestOutboxAgeSeconds,
            metrics.OutboxRetryCount,
            metrics.BusyWorkers,
            metrics.WorkerCapacity);
    }
    public abstract IReadOnlyCollection<Type> ProjectedEventTypes { get; }
    public abstract IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors { get; }

    public EventProjectorReadinessSnapshot Readiness => Volatile.Read(ref _readiness) with
    {
        ProjectorName = ProjectorName
    };

    public EventProjectorReadinessSnapshot GetSnapshot(string projectorName)
    {
        if (!string.Equals(projectorName, ProjectorName, StringComparison.Ordinal))
            throw new ArgumentException($"Projector '{projectorName}' is not owned by this readiness source.", nameof(projectorName));
        return Readiness;
    }

    /// <inheritdoc />
    public virtual async ValueTask ProcessDomainEventAsync(IEvent domainEvent)
        => _ = await ProcessDomainEventWithOutcomeAsync(domainEvent).ConfigureAwait(false);

    async ValueTask<EventProjectorDeliveryResult> ProcessDomainEventWithOutcomeAsync(IEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        if (ShouldDiscardProjection(domainEvent)) return EventProjectorDeliveryResult.Completed;
        if (!GetDescriptorMap().TryGetValue(domainEvent.GetType(), out var descriptor))
        {
            if (_reliabilityOptions.FencedExecutionEnabled)
                return await ExecutionEngine.TerminalizeUnregisteredAsync(domainEvent).ConfigureAwait(false);
            else
                await TerminalizeLegacyUnregisteredAsync(domainEvent).ConfigureAwait(false);
            return EventProjectorDeliveryResult.Completed;
        }

        if (!descriptor.UseDurableReplay)
        {
            await ExecuteTransientDescriptorAsync(domainEvent, descriptor, CancellationToken.None)
                .ConfigureAwait(false);
            return EventProjectorDeliveryResult.Completed;
        }

        if (_reliabilityOptions.FencedExecutionEnabled)
            return await ExecutionEngine.ExecuteAsync(domainEvent, descriptor).ConfigureAwait(false);
        else
            await ExecuteLegacyDescriptorAsync(domainEvent, descriptor).ConfigureAwait(false);
        return EventProjectorDeliveryResult.Completed;
    }

    /// <summary>
    /// Gets the database context for event sourcing operations.
    /// </summary>
    public IEventSourceActorDbContext DbEventSource { get; init; } = IsArgumentNull.Set(dbEventSource);

    /// <summary>
    /// Gets the durable replay queue used for event replay operations.
    /// </summary>
    public IDurableReplayQueue DurableReplayQueue { get; init; } = IsArgumentNull.Set(durableReplayQueue);


    /// <summary>
    /// Gets the runtime context of the command actor that started this projector.
    /// </summary>
    /// <exception cref="InvalidOperationException">The projector has not been started.</exception>
    public ICommandActorContext Context => _context
        ?? throw new InvalidOperationException($"Projector '{ProjectorName}' has not been started.");

    /// <summary>
    /// Gets the logger used for operational and diagnostic messages.
    /// </summary>
    public ILogger Logger { get; init; } = IsArgumentNull.Set(logger);

    /// <summary>
    /// Starts the durable and/or non-durable workers required by the projector's descriptors.
    /// </summary>
    /// <param name="context">The runtime context created for the command actor that owns this projector.</param>
    /// <param name="cancellationToken">A token that cancels startup and the workers started by this call.</param>
    /// <returns>A task-like value that represents the asynchronous startup operation.</returns>
    /// <remarks>
    /// The handler is registered before the queue is started so that recovered durable messages cannot be
    /// consumed before the projector is ready to process them. Call this method from the owning command actor's
    /// startup lifecycle rather than once per projected event batch.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the stage transition, claim fencing and cleanup together so the transaction and error boundary remain reviewable as one operation.")]
    public ValueTask StartAsync(
        ICommandActorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Initialize the descriptor map now; replay, publication and projection
        // workers belong to Application startup, after every actor is initialized.
        _ = GetDescriptorMap();
        _context = context;
        context.SupervisorRuntime?.RegisterProjector(this);
        processingBootstrap = TomasAI.IFM.Shared.EventModelActor.ActorSystemBootstrap.Initializing;
        processingOwner = context.ActorId.Name;
        return TomasAI.IFM.Shared.EventModelActor.ActorSystemBootstrap.Initializing is { } bootstrap
            ? bootstrap.RegisterAsync(this, processingOwner == "ApplicationCommand" ? -1 : 0, token => StartWorkersAsync(context, token), cancellationToken, processingOwner)
            : StartWorkersAsync(context, cancellationToken);
    }

    async ValueTask StartWorkersAsync(
        ICommandActorContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        processingStop?.Dispose();
        processingStop = new CancellationTokenSource();
        ArgumentException.ThrowIfNullOrWhiteSpace(ProjectorName);
        _context = IsArgumentNull.Set(context);
        context.SupervisorRuntime?.RegisterProjector(this);
        var descriptors = GetDescriptorMap().Values;
        var hasDurableDescriptors = descriptors.Any(static descriptor => descriptor.UseDurableReplay);
        var hasTransientDescriptors = HasTransientCommittedEvents || descriptors.Any(static descriptor => !descriptor.UseDurableReplay);
        SetReadiness(false, 0, 0);
        var startupStarted = EventProjectorMetrics.GetStartupTimestamp();
        try
        {
            var workerCapacity = (hasDurableDescriptors ? SeparateCommittedDelivery ? 4 : 2 : 0)
                + (hasTransientDescriptors ? 1 : 0)
                + (hasDurableDescriptors && _reliabilityOptions.TransactionalOutboxEnabled ? 1 : 0);
            EventProjectorMetrics.RegisterProjector(
                ProjectorName,
                workerCapacity);

            if (hasTransientDescriptors)
            {
                var transientQueue = _transientQueue ??= new EventProjectorTransientQueue(
                    ProjectorName,
                    _reliabilityOptions.NonDurableQueueCapacity,
                    Logger,
                    DurableReplayQueue.ReplayDeferredWork,
                    DbEventSource.BusinessClock);
                await transientQueue.StartAsync(
                    ProcessTransientQueuedDomainEventAsync,
                    cancellationToken).ConfigureAwait(false);
            }

            var recovery = new EventProjectorRecoveryResult(0, 0, 0, 0);
            if (hasDurableDescriptors)
            {
                DurableReplayQueue.SetMaxReplayAttemps(
                    ProjectorName,
                    _reliabilityOptions.MaximumReplayAttempts);
                DurableReplayQueue.SetMaxAttemptsReachedAction(
                    ProjectorName,
                    HandleMaximumAttemptsAsync);
                await DurableReplayQueue.PrepareAsync(
                    ProjectorName,
                    _reliabilityOptions.InitialReplayDelay,
                    cancellationToken).ConfigureAwait(false);
                await DurableReplayQueue.DequeueAsync(
                    ProjectorName,
                    ProcessQueuedDomainEventAsync,
                    cancellationToken).ConfigureAwait(false);
                var durableEventTypes = descriptors
                    .Where(static descriptor => descriptor.UseDurableReplay)
                    .Select(static descriptor => descriptor.SourceEventType)
                    .ToArray();
                recovery = _reliabilityOptions.BoundedRecoveryEnabled
                    ? await CreateRecoveryCoordinator().RecoverAsync(
                        ActorName,
                        ProjectorName,
                        durableEventTypes,
                        cancellationToken).ConfigureAwait(false)
                    : await RecoverUncompletedEventsAsync(
                        durableEventTypes,
                        cancellationToken).ConfigureAwait(false);
                if (_reliabilityOptions.TransactionalOutboxEnabled)
                    await OutboxDispatcher.StartAsync(cancellationToken).ConfigureAwait(false);
                if (_reliabilityOptions.BacklogMetricsPollingEnabled)
                    await MetricsObserver.StartAsync(cancellationToken).ConfigureAwait(false);
                await DurableReplayQueue.StartAsync(
                    ProjectorName,
                    _reliabilityOptions.InitialReplayDelay,
                    cancellationToken).ConfigureAwait(false);
            }
            if (hasDurableDescriptors && SeparateCommittedDelivery)
            {
                DurableReplayQueue.SetMaxReplayAttemps(CommittedQueueName,_reliabilityOptions.MaximumReplayAttempts);
                DurableReplayQueue.SetMaxAttemptsReachedAction(CommittedQueueName,HandleMaximumAttemptsAsync);
                await DurableReplayQueue.PrepareAsync(CommittedQueueName,_reliabilityOptions.InitialReplayDelay,cancellationToken).ConfigureAwait(false);
                await DurableReplayQueue.DequeueAsync(CommittedQueueName,ProcessQueuedDomainEventAsync,cancellationToken).ConfigureAwait(false);
                await DurableReplayQueue.StartAsync(CommittedQueueName,_reliabilityOptions.InitialReplayDelay,cancellationToken).ConfigureAwait(false);
            }
            SetReadiness(true, recovery.Discovered, recovery.Queued);
            EventProjectorMetrics.RecordStartup(ProjectorName, "ready", startupStarted);
        }
        catch (Exception ex)
        {
            if (_metricsObserver is not null)
            {
                try
                {
                    await _metricsObserver.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception stopException)
                {
                    global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write15(Logger, stopException, nameof(BaseEventProjector<TActor>), nameof(StartAsync), ProjectorName);
                }
            }
            if (_outboxDispatcher is not null)
            {
                try
                {
                    await _outboxDispatcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception stopException)
                {
                    global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write16(Logger, stopException, nameof(BaseEventProjector<TActor>), nameof(StartAsync), ProjectorName);
                }
            }
            if (hasTransientDescriptors && _transientQueue is not null)
            {
                try
                {
                    await _transientQueue.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception stopException)
                {
                    global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write17(Logger, stopException, nameof(BaseEventProjector<TActor>), nameof(StartAsync), ProjectorName);
                }
            }
            if (hasDurableDescriptors)
            {
                try
                {
                    await DurableReplayQueue.StopAsync(ProjectorName, CancellationToken.None).ConfigureAwait(false);
                    if (SeparateCommittedDelivery) await DurableReplayQueue.StopAsync(CommittedQueueName,CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception stopException)
                {
                    global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write18(Logger, stopException, nameof(BaseEventProjector<TActor>), nameof(StartAsync), ProjectorName);
                }
            }
            _context = null;
            EventProjectorMetrics.UnregisterProjector(ProjectorName);
            SetReadiness(false, 0, 0, ex.Message);
            EventProjectorMetrics.RecordStartup(ProjectorName, "failed", startupStarted);
            throw;
        }
    }

    /// <summary>
    /// Stops the projector's durable process and replay queue workers.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the wait to begin the stop operation.</param>
    /// <returns>A task-like value that represents the asynchronous shutdown operation.</returns>
    /// <remarks>
    /// Queue configuration and the registered handler are retained, allowing a later call to
    /// <see cref="StartAsync(ICommandActorContext, CancellationToken)"/> to restart the projector.
    /// </remarks>
    public async ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        if (processingStop is not null) await processingStop.CancelAsync().ConfigureAwait(false);
        SetReadiness(false, Readiness.RecoveryEventsDiscovered, Readiness.RecoveryEventsQueued);
        var descriptors = GetDescriptorMap().Values;
        var hasDurableDescriptors = descriptors.Any(static descriptor => descriptor.UseDurableReplay);
        var hasTransientDescriptors = HasTransientCommittedEvents || descriptors.Any(static descriptor => !descriptor.UseDurableReplay);
        if (hasTransientDescriptors && _transientQueue is not null)
            await _transientQueue.StopAsync(cancellationToken).ConfigureAwait(false);
        if (_outboxDispatcher is not null)
            await _outboxDispatcher.StopAsync(cancellationToken).ConfigureAwait(false);
        if (_metricsObserver is not null)
            await _metricsObserver.StopAsync(cancellationToken).ConfigureAwait(false);
        if (hasDurableDescriptors)
            await DurableReplayQueue.StopAsync(ProjectorName, cancellationToken).ConfigureAwait(false);
        if (hasDurableDescriptors && SeparateCommittedDelivery)
            await DurableReplayQueue.StopAsync(CommittedQueueName,cancellationToken).ConfigureAwait(false);
        EventProjectorMetrics.UnregisterProjector(ProjectorName);
    }

    /// <summary>
    /// Routes domain events to the durable or non-durable process queue selected by each descriptor.
    /// </summary>
    /// <param name="domainEvents">The domain events to enqueue for asynchronous projection.</param>
    /// <returns>A completed task-like value after all events have been accepted by their selected queues.</returns>
    /// <remarks>
    /// The projector must be started through <see cref="StartAsync(ICommandActorContext, CancellationToken)"/>
    /// during its owning actor's lifecycle.
    /// This method performs data-plane work only and does not reconfigure the queue or replace its handler.
    /// </remarks>
    public async ValueTask DomainEventsProjectionAsync(DomainEventCollection domainEvents)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);
        foreach (var domainEvent in domainEvents)
        {
            if (ShouldDiscardProjection(domainEvent)) continue;
            if (!GetDescriptorMap().TryGetValue(domainEvent.GetType(), out var descriptor))
                throw new InvalidOperationException(
                    $"Event type '{domainEvent.GetType().FullName}' is not registered by projector '{ProjectorName}'.");

            if (!RequiresDurableDelivery(domainEvent)) descriptor = descriptor with { UseDurableReplay = false };
            if (!descriptor.UseDurableReplay)
            {
                var transientQueue = _transientQueue
                    ?? throw new InvalidOperationException(
                        $"Projector '{ProjectorName}' must be started before non-durable events can be queued.");
                if (DropTransientDeliveryWhenFull)
                {
                    if (!transientQueue.TryEnqueueSnapshot(domainEvent))
                        EventProjectorMetrics.RecordEvent(ProjectorName,"intent-dropped","transient-capacity");
                }
                else if (descriptor.ApplySnapshotAsync is not null)
                {
                    if (descriptor.UseDurableReplay || descriptor.PublishTerminalEvent)
                        throw new InvalidOperationException("Single-attempt snapshot projections cannot use durable completion.");
                    if (!transientQueue.TryEnqueueSnapshot(domainEvent))
                    {
                        EventProjectorMetrics.RecordEvent(ProjectorName, "snapshot-admission-dropped", "transient");
                        throw new InvalidOperationException($"Snapshot projection admission failed for projector '{ProjectorName}'; the projection was dropped.");
                    }
                }
                else
                    await transientQueue.EnqueueAsync(domainEvent).ConfigureAwait(false);
                EventProjectorMetrics.RecordEvent(ProjectorName, "accepted", "transient");
                continue;
            }

            if (_reliabilityOptions.FencedExecutionEnabled)
            {
                var state = await ExecutionEngine.InitializeAsync(
                    domainEvent,
                    descriptor,
                    isReplay: false).ConfigureAwait(false);
                if (IsTerminal(state))
                    continue;
                await DurableReplayQueue.EnqueueAsync(CommittedQueueName, domainEvent).ConfigureAwait(false);
                continue;
            }

            var projectionState = CreateInitialState(domainEvent.EventId);

            // Persist the recoverable marker before publishing. If publication fails after the event-log
            // transaction committed, startup recovery will find this state and enqueue the source event again.
            await (DbEventSource.InsertEventProjectorStateAsync(projectionState)).ConfigureAwait(false);

            await DurableReplayQueue.EnqueueAsync(CommittedQueueName, domainEvent).ConfigureAwait(false);
        }
    }

    public Task<IReadOnlyList<EventProjectorExecutionStateReadModel>> GetOperationalStatesAsync(
        EventProjectorOperationalStatus status,
        long afterEventId = 0,
        int batchSize = 256,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ProjectorName);
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        ArgumentOutOfRangeException.ThrowIfNegative(afterEventId);
        if (batchSize is < 1 or > 2_048) throw new ArgumentOutOfRangeException(nameof(batchSize));
        return DbEventSource.GetEventProjectorOperationalStatePageAsync(
            ProjectorName, status, afterEventId, batchSize, cancellationToken);
    }

    public async ValueTask<bool> RetryExactAsync(
        long eventId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        var eventLog = await DbEventSource.GetEventLogByEventIdAsync(eventId, cancellationToken).ConfigureAwait(false);
        if (eventLog is null)
            return false;
        var domainEvent = eventLog.ToDomainEvent();
        if (ShouldDiscardProjection(domainEvent) || domainEvent is UnknownEvent
            || !GetDescriptorMap().TryGetValue(domainEvent.GetType(), out var descriptor)
            || !descriptor.UseDurableReplay || !RequiresDurableDelivery(domainEvent))
            return false;
        ArgumentException.ThrowIfNullOrWhiteSpace(ProjectorName);
        var state = await DbEventSource.TryRetryEventProjectorExecutionAsync(
            eventId, ProjectorName, DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
        if (state is null)
            return false;
        await DurableReplayQueue.EnqueueAsync(ProjectorName, domainEvent, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async ValueTask<bool> SkipAsync(
        long eventId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ProjectorName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Length > 2_000) throw new ArgumentOutOfRangeException(nameof(reason));
        return await DbEventSource.TrySkipEventProjectorExecutionAsync(
            eventId, ProjectorName, reason, DateTime.UtcNow, cancellationToken).ConfigureAwait(false) is not null;
    }

    async Task<EventProjectorDeliveryResult> ProcessQueuedDomainEventAsync(IEvent domainEvent)
    {
        if (processingBootstrap is not null) await processingBootstrap.WaitForBusinessAsync(processingOwner, processingStop?.Token ?? CancellationToken.None).ConfigureAwait(false);
        // A retired disposable payload is acknowledged without applying history or publishing live effects.
        if (ShouldDiscardProjection(domainEvent)) return EventProjectorDeliveryResult.Completed;
        if (GetDescriptorMap().TryGetValue(domainEvent.GetType(), out var descriptor)
            && !descriptor.UseDurableReplay)
        {
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write13(Logger, null, nameof(BaseEventProjector<TActor>), nameof(ProcessQueuedDomainEventAsync), domainEvent.EventId, domainEvent.GetType().Name, ProjectorName);
            return EventProjectorDeliveryResult.Completed;
        }

        if (!RequiresDurableDelivery(domainEvent))
        {
            // Retire old intent deliveries without running a historical strategy decision.
            await SkipAsync(domainEvent.EventId,"Market intent is not recoverable").ConfigureAwait(false);
            return EventProjectorDeliveryResult.Completed;
        }
        if (_reliabilityOptions.FencedExecutionEnabled)
            return await ProcessDomainEventWithOutcomeAsync(domainEvent).ConfigureAwait(false);

        var currentState = await (DbEventSource.GetEventProjectorStateAsync(domainEvent.EventId, ProjectorName)).ConfigureAwait(false);

        if (currentState is null)
        {
            currentState = CreateInitialState(domainEvent.EventId);
            await (DbEventSource.InsertEventProjectorStateAsync(currentState)).ConfigureAwait(false);
        }

        if (IsTerminal(currentState))
            return EventProjectorDeliveryResult.Completed;

        await (ProcessDomainEventAsync(domainEvent)).ConfigureAwait(false);
        return EventProjectorDeliveryResult.Completed;
    }

    async ValueTask ProcessTransientQueuedDomainEventAsync(
        IEvent domainEvent,
        CancellationToken cancellationToken)
    {
        if (processingBootstrap is not null) await processingBootstrap.WaitForBusinessAsync(processingOwner, cancellationToken).ConfigureAwait(false);
        if (!GetDescriptorMap().TryGetValue(domainEvent.GetType(), out var descriptor))
        {
            EventProjectorMetrics.RecordEvent(ProjectorName, "unregistered", "transient");
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write10(Logger, null, nameof(BaseEventProjector<TActor>), nameof(ProcessTransientQueuedDomainEventAsync), domainEvent.EventId, domainEvent.GetType().FullName, ProjectorName);
            return;
        }
        if (!RequiresDurableDelivery(domainEvent)) descriptor = descriptor with { UseDurableReplay = false };
        if (descriptor.UseDurableReplay)
        {
            EventProjectorMetrics.RecordEvent(ProjectorName, "misrouted", "transient");
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write11(Logger, null, nameof(BaseEventProjector<TActor>), nameof(ProcessTransientQueuedDomainEventAsync), domainEvent.EventId, domainEvent.GetType().FullName, ProjectorName);
            return;
        }

        await ExecuteTransientDescriptorAsync(domainEvent, descriptor, cancellationToken).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the stage transition, claim fencing and cleanup together so the transaction and error boundary remain reviewable as one operation.")]
    async ValueTask ExecuteTransientDescriptorAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        EventProjectorMetrics.WorkerBusy(ProjectorName);
        try
        {
            if (descriptor.PublishProcessingEvent && !descriptor.PublishProcessingAfterApply)
            {
                try
                {
                    await PublishProjectionEventAsync(domainEvent, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    EventProjectorMetrics.RecordEvent(
                        ProjectorName,
                        "processing-publication-failed",
                        "transient");
                    global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write19(Logger, ex, nameof(BaseEventProjector<TActor>), nameof(ExecuteTransientDescriptorAsync), domainEvent.EventId, ProjectorName);
                }
            }

            EventProjectionApplyResult result;
            try
            {
                if (descriptor.ApplySnapshotAsync is not null)
                {
                    if (descriptor.UseDurableReplay || descriptor.PublishTerminalEvent)
                        throw new InvalidOperationException("Single-attempt snapshot projections cannot use durable completion.");
                    result = await descriptor.ApplySnapshotAsync(domainEvent, cancellationToken).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("The snapshot action returned no result.");
                }
                else
                {
                    var eventStreamId = await ResolveTransientEventStreamIdAsync(
                        domainEvent,
                        cancellationToken).ConfigureAwait(false);
                    if (eventStreamId <= 0)
                        throw new InvalidOperationException(
                            $"Event stream identity is missing for event {domainEvent.EventId}.");

                    result = await descriptor.ApplyAsync(
                        domainEvent,
                        new ProjectionExecutionContext(
                            ProjectorName,
                            domainEvent.EventId,
                            eventStreamId,
                            new EventProjectorEffectIdentity(
                                ProjectorName,
                                domainEvent.EventId,
                                EventProjectorEffectKind.TargetProjection),
                            Guid.NewGuid(),
                            descriptor.IdempotencyStrategy,
                            cancellationToken)).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("The projection action returned no result.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                EventProjectorMetrics.RecordEvent(ProjectorName, "apply-failed", "transient");
                global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write20(Logger, ex, nameof(BaseEventProjector<TActor>), nameof(ExecuteTransientDescriptorAsync), domainEvent.EventId, domainEvent.GetType().FullName, ProjectorName);
                if (descriptor.PublishTerminalEvent)
                {
                    await PublishTransientFailureAsync(
                        domainEvent,
                        descriptor,
                        ex,
                        cancellationToken).ConfigureAwait(false);
                }
                return;
            }

            switch (result.Outcome)
            {
                case EventProjectionApplyOutcome.Applied:
                case EventProjectionApplyOutcome.AlreadyApplied:
                    if (descriptor.PublishProcessingEvent && descriptor.PublishProcessingAfterApply)
                    {
                        await PublishProjectionEventAsync(domainEvent, cancellationToken).ConfigureAwait(false);
                    }
                    if (descriptor.PublishTerminalEvent)
                    {
                        await PublishTransientCompletionAsync(
                            domainEvent,
                            descriptor,
                            cancellationToken).ConfigureAwait(false);
                    }
                    EventProjectorMetrics.RecordEvent(ProjectorName, "completed", "transient");
                    break;

                case EventProjectionApplyOutcome.Superseded:
                    EventProjectorMetrics.RecordEvent(ProjectorName, "superseded", "transient");
                    break;

                case EventProjectionApplyOutcome.Failed:
                    EventProjectorMetrics.RecordEvent(ProjectorName, "apply-failed", "transient");
                    if (descriptor.PublishTerminalEvent)
                    {
                        await PublishTransientFailureAsync(
                            domainEvent,
                            descriptor,
                            new InvalidOperationException(result.ErrorMessage),
                            cancellationToken).ConfigureAwait(false);
                    }
                    break;

                default:
                    EventProjectorMetrics.RecordEvent(ProjectorName, "apply-failed", "transient");
                    if (descriptor.PublishTerminalEvent)
                    {
                        await PublishTransientFailureAsync(
                            domainEvent,
                            descriptor,
                            new InvalidOperationException(
                                $"Unsupported projection outcome '{result.Outcome}'."),
                            cancellationToken).ConfigureAwait(false);
                    }
                    break;
            }
        }
        finally
        {
            EventProjectorMetrics.WorkerAvailable(ProjectorName);
        }
    }

    async ValueTask<long> ResolveTransientEventStreamIdAsync(
        IEvent domainEvent,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(domainEvent.AggregateId))
        {
            var eventStreamId = await DbEventSource.GetEventStreamIdAsync(
                domainEvent.AggregateId,
                cancellationToken).ConfigureAwait(false);
            if (eventStreamId > 0)
                return eventStreamId;
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(domainEvent.EventId);
        var eventLog = await DbEventSource.GetEventLogByEventIdAsync(
            domainEvent.EventId,
            cancellationToken).ConfigureAwait(false);
        return eventLog?.EventStreamId ?? 0;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async ValueTask PublishTransientCompletionAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        try
        {
            var completedEvent = descriptor.CompletedEventFactory(domainEvent)
                ?? throw new InvalidOperationException(
                    $"The completion-event factory returned null for {domainEvent.GetType().Name}.");
            await PublishProjectionEventAsync(completedEvent, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            EventProjectorMetrics.RecordEvent(
                ProjectorName,
                "terminal-publication-failed",
                "transient");
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write12(Logger, ex, nameof(BaseEventProjector<TActor>), nameof(PublishTransientCompletionAsync), domainEvent.EventId, ProjectorName);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async ValueTask PublishTransientFailureAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        Exception failure,
        CancellationToken cancellationToken)
    {
        try
        {
            var failedEvent = descriptor.FailedEventFactory(domainEvent, failure)
                ?? throw new InvalidOperationException(
                    $"The failure-event factory returned null for {domainEvent.GetType().Name}.");
            await PublishProjectionEventAsync(failedEvent, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            EventProjectorMetrics.RecordEvent(
                ProjectorName,
                "terminal-publication-failed",
                "transient");
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write14(Logger, ex, nameof(BaseEventProjector<TActor>), nameof(PublishTransientFailureAsync), domainEvent.EventId, ProjectorName);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the stage transition, claim fencing and cleanup together so the transaction and error boundary remain reviewable as one operation.")]
    async ValueTask ExecuteLegacyDescriptorAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor)
    {
        var currentState = await (DbEventSource.GetEventProjectorStateAsync(domainEvent.EventId, ProjectorName)).ConfigureAwait(false)
            ?? throw new InvalidOperationException(
                $"Projection state was not initialized for event {domainEvent.EventId} and projector '{ProjectorName}'.");


        try
        {
            while (!IsTerminal(currentState))
            {
                switch (currentState.Stage)
                {
                    case EventProjectorStageType.PublishProcessingEvent:
                        if (descriptor.PublishProcessingEvent && !descriptor.PublishProcessingAfterApply)
                            await PublishProjectionEventAsync(domainEvent, CancellationToken.None).ConfigureAwait(false);
                        currentState = currentState with
                        {
                            Stage = EventProjectorStageType.ApplyProjection,
                            Outcome = EventProjectorOutcomeType.Processing,
                            UpdatedTimestamp = DateTime.UtcNow
                        };
                        await PersistLegacyStateAsync(
                            currentState).ConfigureAwait(false);
                        break;

                    case EventProjectorStageType.ApplyProjection:
                        var executionState = await DbEventSource.GetEventProjectorExecutionStateAsync(
                            new EventProjectorIdentity(domainEvent.EventId, ProjectorName)).ConfigureAwait(false);
                        var eventStreamId = executionState?.EventStreamId ?? 0;
                        if (eventStreamId <= 0 && !string.IsNullOrWhiteSpace(domainEvent.AggregateId))
                            eventStreamId = await DbEventSource.GetEventStreamIdAsync(domainEvent.AggregateId).ConfigureAwait(false);
                        if (eventStreamId <= 0)
                            throw new InvalidOperationException($"Event stream identity is missing for event {domainEvent.EventId}.");

                        var applyResult = await descriptor.ApplyAsync(
                            domainEvent,
                            new ProjectionExecutionContext(
                                ProjectorName,
                                domainEvent.EventId,
                                eventStreamId,
                                new EventProjectorEffectIdentity(
                                    ProjectorName,
                                    domainEvent.EventId,
                                    EventProjectorEffectKind.TargetProjection),
                                Guid.NewGuid(),
                                descriptor.IdempotencyStrategy,
                                CancellationToken.None)).ConfigureAwait(false);
                        if (applyResult.Success && descriptor.PublishProcessingEvent &&
                            descriptor.PublishProcessingAfterApply)
                        {
                            await PublishProjectionEventAsync(domainEvent, CancellationToken.None).ConfigureAwait(false);
                        }
                        currentState = currentState with
                        {
                            Stage = LegacyStageAfterApply(applyResult.Success, descriptor.PublishTerminalEvent),
                            Outcome = LegacyOutcomeAfterApply(applyResult.Success, descriptor.PublishTerminalEvent),
                            ErrorMessage = applyResult.ErrorMessage,
                            UpdatedTimestamp = DateTime.UtcNow
                        };
                        await PersistLegacyStateAsync(
                            currentState).ConfigureAwait(false);
                        break;

                    case EventProjectorStageType.PublishCompletedEvent:
                        var completedEvent = descriptor.CompletedEventFactory(domainEvent)
                            ?? throw new InvalidOperationException(
                                $"The completion-event factory returned null for {domainEvent.GetType().Name}.");
                        await PublishProjectionEventAsync(completedEvent, CancellationToken.None).ConfigureAwait(false);
                        currentState = currentState with
                        {
                            Stage = EventProjectorStageType.Completed,
                            Outcome = EventProjectorOutcomeType.Completed,
                            UpdatedTimestamp = DateTime.UtcNow
                        };
                        await PersistLegacyStateAsync(currentState).ConfigureAwait(false);
                        break;

                    case EventProjectorStageType.PublishFailedEvent:
                        if (!descriptor.PublishTerminalEvent)
                        {
                            currentState = currentState with
                            {
                                Stage = EventProjectorStageType.Completed,
                                Outcome = EventProjectorOutcomeType.Failed,
                                UpdatedTimestamp = DateTime.UtcNow
                            };
                            await PersistLegacyStateAsync(currentState).ConfigureAwait(false);
                            break;
                        }
                        var failedEvent = descriptor.FailedEventFactory(
                            domainEvent,
                            new InvalidOperationException(currentState.ErrorMessage));
                        if (failedEvent is not null)
                            await PublishProjectionEventAsync(failedEvent, CancellationToken.None).ConfigureAwait(false);
                        currentState = currentState with
                        {
                            Stage = EventProjectorStageType.Completed,
                            Outcome = EventProjectorOutcomeType.Failed,
                            UpdatedTimestamp = DateTime.UtcNow
                        };
                        await PersistLegacyStateAsync(currentState).ConfigureAwait(false);
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"Invalid stage {currentState.Stage} for event {domainEvent.EventId}.");
                }
            }
        }
        catch (Exception ex)
        {
            currentState = currentState with
            {
                Outcome = EventProjectorOutcomeType.Retrying,
                ErrorMessage = ex.Message,
                UpdatedTimestamp = DateTime.UtcNow
            };
            await PersistLegacyStateAsync(currentState).ConfigureAwait(false);
            throw;
        }
    }

    async Task PersistLegacyStateAsync(EventProjectorStateReadModel state)
    {
        await DbEventSource.InsertEventProjectorStateAsync(state).ConfigureAwait(false);
    }

    async ValueTask TerminalizeLegacyUnregisteredAsync(IEvent domainEvent)
    {
        var state = await (DbEventSource.GetEventProjectorStateAsync(domainEvent.EventId, ProjectorName)).ConfigureAwait(false)
            ?? CreateInitialState(domainEvent.EventId);
        state = state with
        {
            Stage = EventProjectorStageType.Completed,
            Outcome = EventProjectorOutcomeType.Failed,
            ErrorMessage = $"Event type '{domainEvent.GetType().FullName}' is not registered by projector '{ProjectorName}'.",
            UpdatedTimestamp = DateTime.UtcNow
        };
        await PersistLegacyStateAsync(state).ConfigureAwait(false);
    }

    async Task<EventProjectorDeliveryResult> HandleMaximumAttemptsAsync(IEvent domainEvent)
    {
        if (_reliabilityOptions.FencedExecutionEnabled)
        {
            if (GetDescriptorMap().TryGetValue(domainEvent.GetType(), out var descriptor))
                return await ExecutionEngine.HandleMaximumAttemptsAsync(domainEvent, descriptor).ConfigureAwait(false);
            else
                return await ExecutionEngine.TerminalizeUnregisteredAsync(domainEvent).ConfigureAwait(false);
        }

        var state = await (DbEventSource.GetEventProjectorStateAsync(domainEvent.EventId, ProjectorName)).ConfigureAwait(false)
            ?? CreateInitialState(domainEvent.EventId);
        state = state with
        {
            Stage = EventProjectorStageType.Completed,
            Outcome = EventProjectorOutcomeType.Failed,
            ErrorMessage = $"Maximum {_reliabilityOptions.MaximumReplayAttempts} attempts reached for event {domainEvent.EventId} of type {domainEvent.GetType().Name}.",
            UpdatedTimestamp = DateTime.UtcNow
        };
        await PersistLegacyStateAsync(state).ConfigureAwait(false);
        return EventProjectorDeliveryResult.Completed;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the stage transition, claim fencing and cleanup together so the transaction and error boundary remain reviewable as one operation.")]
    async ValueTask<EventProjectorRecoveryResult> RecoverUncompletedEventsAsync(
        IReadOnlyCollection<Type> durableEventTypes,
        CancellationToken cancellationToken)
    {
        var eventNames = durableEventTypes
            .Select(eventType => eventType.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var eventLogs = await (DbEventSource.GetUncompletedEventProjectorEventsAsync(
            ProjectorName,
            eventNames,
            cancellationToken)).ConfigureAwait(false) ?? [];

        long queued = 0;
        long terminalFailures = 0;
        foreach (var eventLog in eventLogs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var domainEvent = eventLog.ToDomainEvent();
            if (ShouldDiscardProjection(domainEvent)) continue;
            if (domainEvent is UnknownEvent)
            {
                var failedState = CreateInitialState(eventLog.EventVersion) with
                {
                    Stage = EventProjectorStageType.Completed,
                    Outcome = EventProjectorOutcomeType.Failed,
                    ErrorMessage = $"Unable to deserialize event '{eventLog.EventName}' from event log version {eventLog.EventVersion}."
                };
                await (DbEventSource.InsertEventProjectorStateAsync(
                    failedState,
                    cancellationToken)).ConfigureAwait(false);
                terminalFailures++;
                global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write21(Logger, null, nameof(BaseEventProjector<TActor>), nameof(RecoverUncompletedEventsAsync), eventLog.EventVersion, eventLog.EventName, ProjectorName);
                continue;
            }

            var currentState = await (DbEventSource.GetEventProjectorStateAsync(
                eventLog.EventVersion,
                ProjectorName,
                cancellationToken)).ConfigureAwait(false);
            if (currentState is null)
            {
                global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write22(Logger, null, nameof(BaseEventProjector<TActor>), nameof(RecoverUncompletedEventsAsync), eventLog.EventVersion, ProjectorName);
                continue;
            }
            if (IsTerminal(currentState))
                continue;

            await (DbEventSource.InsertEventProjectorStateAsync(
                currentState,
                cancellationToken)).ConfigureAwait(false);

            await DurableReplayQueue.EnqueueAsync(ProjectorName, domainEvent, cancellationToken).ConfigureAwait(false);
            queued++;
        }

        if (eventLogs.Count > 0)
        {
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write23(Logger, null, nameof(BaseEventProjector<TActor>), nameof(RecoverUncompletedEventsAsync), eventLogs.Count, ProjectorName);
        }
        return new EventProjectorRecoveryResult(eventLogs.Count, queued, 0, terminalFailures);
    }

    EventProjectorRecoveryCoordinator CreateRecoveryCoordinator()
        => new(
            DbEventSource,
            DurableReplayQueue,
            _reliabilityOptions,
            Logger,
            ShouldDiscardProjection);

    EventProjectorExecutionEngine ExecutionEngine
    {
        get
        {
            var engine = Volatile.Read(ref _executionEngine);
            if (engine is not null)
                return engine;
            var created = new EventProjectorExecutionEngine(
                DbEventSource,
                _reliabilityOptions,
                ActorName,
                ProjectorName,
                PublishProjectionEventAsync,
                SignalOutbox,
                Logger,
                DbEventSource.BusinessClock,
                DurableReplayQueue.ReplayDurableEffects)
                { BusinessClockAccessor = () => DbEventSource.BusinessClock };
            return Interlocked.CompareExchange(ref _executionEngine, created, null) ?? created;
        }
    }

    EventProjectorOutboxDispatcher OutboxDispatcher
    {
        get
        {
            var dispatcher = Volatile.Read(ref _outboxDispatcher);
            if (dispatcher is not null)
                return dispatcher;
            var created = new EventProjectorOutboxDispatcher(
                DbEventSource,
                _reliabilityOptions,
                ProjectorName,
                PublishProjectionEventAsync,
                Logger,
                token => processingBootstrap?.WaitForBusinessAsync(processingOwner, token) ?? Task.CompletedTask,
                DurableReplayQueue.ReplayDurableEffects);
            return Interlocked.CompareExchange(ref _outboxDispatcher, created, null) ?? created;
        }
    }

    EventProjectorMetricsObserver MetricsObserver
    {
        get
        {
            var observer = Volatile.Read(ref _metricsObserver);
            if (observer is not null)
                return observer;
            var created = new EventProjectorMetricsObserver(
                DbEventSource,
                _reliabilityOptions,
                ProjectorName,
                Logger);
            return Interlocked.CompareExchange(ref _metricsObserver, created, null) ?? created;
        }
    }

    /// <summary>Reads effective, immutable dispatch contracts, including the configured durable allowlist.</summary>
    public System.Collections.Immutable.ImmutableArray<SupervisorProjectionContract> CaptureProjectionContracts()
        => GetDescriptorMap().Values
            .OrderBy(static descriptor => descriptor.SourceEventType.FullName, StringComparer.Ordinal)
            .Select(descriptor => new SupervisorProjectionContract(ActorName, ProjectorName,
                descriptor.SourceEventType, descriptor.UseDurableReplay, descriptor.IdempotencyStrategy,
                descriptor.PublishTerminalEvent))
            .ToImmutableArray();

    void SignalOutbox()
    {
        if (_reliabilityOptions.TransactionalOutboxEnabled)
            OutboxDispatcher.Signal();
    }

    FrozenDictionary<Type, EventProjectionDescriptor> GetDescriptorMap()
    {
        var current = Volatile.Read(ref _descriptorMap);
        if (current is not null)
            return current;

        lock (_descriptorLock)
        {
            current = _descriptorMap;
            if (current is not null)
                return current;

            var descriptors = ProjectionDescriptors?.ToArray()
                ?? throw new InvalidOperationException($"Projector '{ProjectorName}' returned null descriptors.");
            if (descriptors.Length == 0)
                throw new InvalidOperationException($"Projector '{ProjectorName}' has no projection descriptors.");
            var duplicate = descriptors
                .GroupBy(descriptor => descriptor.SourceEventType)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicate is not null)
                throw new InvalidOperationException(
                    $"Projector '{ProjectorName}' registers '{duplicate.Key.FullName}' more than once.");

            var advertisedTypes = ProjectedEventTypes.ToHashSet();
            var descriptorTypes = descriptors.Select(descriptor => descriptor.SourceEventType).ToHashSet();
            if (!advertisedTypes.SetEquals(descriptorTypes))
                throw new InvalidOperationException(
                    $"Projector '{ProjectorName}' event types do not match its immutable descriptors.");

            if (_reliabilityOptions.DurableProjectorAllowlist is { } durableNames
                && !durableNames.Contains(ProjectorName, StringComparer.Ordinal))
                descriptors = descriptors.Select(static descriptor => descriptor with
                {
                    UseDurableReplay = false
                }).ToArray();

            current = descriptors.ToFrozenDictionary(descriptor => descriptor.SourceEventType);
            Volatile.Write(ref _descriptorMap, current);
            return current;
        }
    }

    /// <summary>Allows monitoring projectors to suppress notifications without skipping storage projection.</summary>
    /// <param name="domainEvent">The committed event being considered for publication.</param>
    /// <returns>True to publish the event through its existing delivery contract.</returns>
    protected virtual bool ShouldPublishProjectionEvent(IEvent domainEvent) => true;

    /// <summary>Excludes disposable observations from admission, persisted recovery and old queue deliveries.</summary>
    protected virtual bool ShouldDiscardProjection(IEvent domainEvent) => false;

    async ValueTask PublishProjectionEventAsync(IEvent domainEvent, CancellationToken cancellationToken)
    {
        if (!ShouldPublishProjectionEvent(domainEvent)) return;
        domainEvent.CheckForEmptyCommandId();
        EventInitHelper.SetProperty(
            domainEvent,
            nameof(IEvent.Subject),
            new ActorSubject(
                ActorType.Event,
                domainEvent.Subject.Name.Replace("Denormalizer", "Event", StringComparison.Ordinal),
                domainEvent.Subject.Verb,
                domainEvent.Subject.EntityId));
        var publisher = EventPublishers.GetOrAdd(domainEvent.GetType(), CreateEventPublisher);
        await publisher(Context, domainEvent, cancellationToken).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S3011", Justification = "Only a fixed private publication method on this class is reflected; the event type supplies generic arguments.")]
    static Func<ICommandActorContext, IEvent, CancellationToken, ValueTask> CreateEventPublisher(Type eventType)
    {
        var eventInterface = eventType.GetInterfaces().SingleOrDefault(type =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEvent<>))
            ?? throw new InvalidOperationException($"Event type '{eventType.FullName}' has no typed IEvent contract.");
        var entityIdType = eventInterface.GetGenericArguments()[0];
        var method = typeof(BaseEventProjector<TActor>)
            .GetMethod(nameof(PublishTypedEventAsync), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(eventType, entityIdType);
        return method.CreateDelegate<Func<ICommandActorContext, IEvent, CancellationToken, ValueTask>>();
    }

    static EventProjectorStageType LegacyStageAfterApply(bool success, bool publishTerminal)
    {
        if (!success) return EventProjectorStageType.PublishFailedEvent;
        return publishTerminal ? EventProjectorStageType.PublishCompletedEvent : EventProjectorStageType.Completed;
    }

    static EventProjectorOutcomeType LegacyOutcomeAfterApply(bool success, bool publishTerminal)
    {
        if (!success) return EventProjectorOutcomeType.Retrying;
        return publishTerminal ? EventProjectorOutcomeType.Processing : EventProjectorOutcomeType.Completed;
    }

    static ValueTask PublishTypedEventAsync<TEvent, TEntityId>(
        ICommandActorContext context,
        IEvent domainEvent,
        CancellationToken cancellationToken)
        where TEvent : class, IEvent<TEntityId>
        where TEntityId : IActorEntityId
        => context.SendAsync<TEvent, TEntityId>((TEvent)domainEvent, cancellationToken);

    void SetReadiness(
        bool isReady,
        long recoveryEventsDiscovered,
        long recoveryEventsQueued,
        string failureReason = "")
    {
        Volatile.Write(ref _readiness, new EventProjectorReadinessSnapshot(
            ProjectorName,
            isReady,
            recoveryEventsDiscovered,
            recoveryEventsQueued,
            DateTimeOffset.UtcNow,
            failureReason));
        EventProjectorMetrics.SetReadiness(ProjectorName, isReady);
    }

    EventProjectorStateReadModel CreateInitialState(long eventId)
    {
        var now = DateTime.UtcNow;
        return new EventProjectorStateReadModel(
            eventId: eventId,
            actorName: ActorName,
            projectorName: ProjectorName,
            isReplay: false,
            attemptNumber: 0,
            stage: EventProjectorStageType.PublishProcessingEvent,
            outcome: EventProjectorOutcomeType.Processing,
            createdTimestamp: now,
            updatedTimestamp: now);
    }

    static bool IsTerminal(EventProjectorStateReadModel state)
        => state.Stage == EventProjectorStageType.Completed
            || state.Outcome is EventProjectorOutcomeType.Completed
                or EventProjectorOutcomeType.Failed
                or EventProjectorOutcomeType.Cancelled
                or EventProjectorOutcomeType.Superseded
                or EventProjectorOutcomeType.AlreadyCompleted;

    static bool IsTerminal(EventProjectorExecutionStateReadModel state)
        => state.Stage == EventProjectorStageType.Completed
            || state.Outcome is EventProjectorOutcomeType.Completed
                or EventProjectorOutcomeType.Failed
                or EventProjectorOutcomeType.Cancelled
                or EventProjectorOutcomeType.Superseded
                or EventProjectorOutcomeType.AlreadyCompleted;

}
