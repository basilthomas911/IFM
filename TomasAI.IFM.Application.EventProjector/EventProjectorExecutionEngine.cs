using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.EventProjector;

/// <summary>
/// Executes immutable projection descriptors behind a leased, compare-and-set projector state machine.
/// </summary>
internal sealed class EventProjectorExecutionEngine(
    IEventSourceActorDbContext eventSource,
    EventProjectorReliabilityOptions options,
    string actorName,
    string projectorName,
    Func<IEvent, CancellationToken, ValueTask> publishAsync,
    Action signalOutbox,
    ILogger logger, TimeProvider? timeProvider = null,
    TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayDurableEffectTracker? replayEffects = null)
{
    readonly IEventSourceActorDbContext _eventSource = eventSource ?? throw new ArgumentNullException(nameof(eventSource));
    readonly EventProjectorReliabilityOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
    readonly string _actorName = RequireName(actorName, nameof(actorName));
    readonly string _projectorName = RequireName(projectorName, nameof(projectorName));
    readonly Func<IEvent, CancellationToken, ValueTask> _publishAsync = publishAsync ?? throw new ArgumentNullException(nameof(publishAsync));
    readonly Action _signalOutbox = signalOutbox ?? throw new ArgumentNullException(nameof(signalOutbox));
    readonly TimeProvider _businessClock = timeProvider ?? TimeProvider.System;
    internal Func<TimeProvider>? BusinessClockAccessor { get; init; }
    TimeProvider BusinessClock => BusinessClockAccessor is { } resolve
        ? resolve() ?? throw new InvalidOperationException("PROJECTOR.EXPLICIT_BUSINESS_CLOCK_REQUIRED") : _businessClock;
    readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Task<EventProjectorExecutionStateReadModel> InitializeAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        bool isReplay,
        CancellationToken cancellationToken = default)
    {
        var started = EventProjectorMetrics.GetAcquireTimestamp();
        return started == 0 ? InitializeCoreAsync(domainEvent, descriptor, isReplay, cancellationToken)
            : InitializeMeasuredAsync(domainEvent, descriptor, isReplay, cancellationToken, started);
    }

    async Task<EventProjectorExecutionStateReadModel> InitializeMeasuredAsync(
        IEvent domainEvent, EventProjectionDescriptor descriptor, bool isReplay, CancellationToken cancellationToken, long started)
    {
        var outcome = "failed";
        try
        {
            var result = await InitializeCoreAsync(domainEvent, descriptor, isReplay, cancellationToken).ConfigureAwait(false);
            outcome = "completed"; return result;
        }
        finally { EventProjectorMetrics.RecordAcquire(_projectorName, "initialize", outcome, started); }
    }

    async Task<EventProjectorExecutionStateReadModel> InitializeCoreAsync(
        IEvent domainEvent, EventProjectionDescriptor descriptor, bool isReplay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (domainEvent.EventId <= 0)
            throw new ArgumentOutOfRangeException(nameof(domainEvent), "A persisted event ID is required.");

        var existing = await _eventSource.GetEventProjectorExecutionStateAsync(
            new EventProjectorIdentity(domainEvent.EventId, _projectorName), cancellationToken).ConfigureAwait(false);
        if (existing is not null)
            return existing;

        var nowUtc = DateTime.UtcNow;
        var initialStage = descriptor.PublishProcessingEvent && !descriptor.PublishProcessingAfterApply
            ? EventProjectorStageType.PublishProcessingEvent
            : EventProjectorStageType.ApplyProjection;
        var initial = new EventProjectorExecutionStateReadModel(
            domainEvent.EventId,
            _actorName,
            _projectorName,
            isReplay,
            0,
            EventProjectorOutcomeType.Processing,
            initialStage,
            string.Empty,
            nowUtc,
            nowUtc,
            0,
            domainEvent.GetType().Name,
            0,
            null,
            null,
            0,
            null,
            null,
            string.Empty,
            EventProjectorStageType.None,
            nowUtc);
        return await _eventSource.TryCreateEventProjectorExecutionStateAsync(initial, cancellationToken).ConfigureAwait(false)
            ?? await _eventSource.GetEventProjectorExecutionStateAsync(
                new EventProjectorIdentity(domainEvent.EventId, _projectorName), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Unable to initialize projector state for event {domainEvent.EventId}.");
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the stage transition, claim fencing and cleanup together so the transaction and error boundary remain reviewable as one operation.")]
    public async Task<EventProjectorDeliveryResult> ExecuteAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        EventProjectorMetrics.RecordEvent(_projectorName, "accepted");
        ArgumentNullException.ThrowIfNull(domainEvent);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (domainEvent.EventId <= 0)
            throw new ArgumentOutOfRangeException(nameof(domainEvent), "A persisted event ID is required.");

        // Admission normally initialized this row already. The atomic claim returns the
        // current fenced state, so a preceding read would not add any authority.
        var executionToken = Guid.NewGuid();
        var claimAtUtc = DateTime.UtcNow;
        var state = await ClaimAsync(
            new EventProjectorLease(domainEvent.EventId, _projectorName, executionToken,
                claimAtUtc, _options.ClaimLeaseDuration),
            cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            var current = await _eventSource.GetEventProjectorExecutionStateAsync(
                new EventProjectorIdentity(domainEvent.EventId, _projectorName), cancellationToken).ConfigureAwait(false);
            if (current is not null)
                return await HandleClaimNotAcquiredAsync(
                    domainEvent.EventId, claimAtUtc, cancellationToken, current).ConfigureAwait(false);

            state = await InitializeAsync(domainEvent, descriptor, isReplay: false, cancellationToken).ConfigureAwait(false);
            if (IsTerminal(state))
            {
                EventProjectorMetrics.RecordEvent(_projectorName, "already-completed");
                return EventProjectorDeliveryResult.Completed;
            }
            claimAtUtc = DateTime.UtcNow;
            state = await ClaimAsync(
                new EventProjectorLease(domainEvent.EventId, _projectorName, executionToken,
                    claimAtUtc, _options.ClaimLeaseDuration), cancellationToken).ConfigureAwait(false);
            if (state is null)
                return await HandleClaimNotAcquiredAsync(
                    domainEvent.EventId, claimAtUtc, cancellationToken).ConfigureAwait(false);
        }

        EventProjectorMetrics.RecordEvent(_projectorName, "claimed");
        EventProjectorMetrics.WorkerBusy(_projectorName);
        try
        {
            while (!IsTerminal(state))
            {
                var stage = state.Stage;
                var stageStarted = EventProjectorMetrics.GetTimestamp();
                try
                {
                    state = stage switch
                    {
                        EventProjectorStageType.ValidateSourceEvent => await TransitionAsync(
                            state,
                            executionToken,
                            descriptor.PublishProcessingEvent && !descriptor.PublishProcessingAfterApply
                                ? EventProjectorStageType.PublishProcessingEvent
                                : EventProjectorStageType.ApplyProjection,
                            EventProjectorStageType.ValidateSourceEvent,
                            cancellationToken: cancellationToken).ConfigureAwait(false),
                        EventProjectorStageType.PublishProcessingEvent => await PublishProcessingAsync(
                            domainEvent, descriptor, state, executionToken, cancellationToken).ConfigureAwait(false),
                        EventProjectorStageType.ApplyProjection => await ApplyProjectionAsync(
                            domainEvent, descriptor, state, executionToken, cancellationToken).ConfigureAwait(false),
                        EventProjectorStageType.PublishCompletedEvent => await PublishCompletedAsync(
                            domainEvent, descriptor, state, executionToken, cancellationToken).ConfigureAwait(false),
                        EventProjectorStageType.PublishFailedEvent => await PublishFailedAsync(
                            domainEvent, descriptor, state, executionToken, cancellationToken).ConfigureAwait(false),
                        EventProjectorStageType.PersistCompletion => await TerminalizeAsync(
                            state,
                            executionToken,
                            EventProjectorOutcomeType.Completed,
                            EventProjectorStageType.PersistCompletion,
                            cancellationToken: cancellationToken).ConfigureAwait(false),
                        _ => throw new InvalidOperationException(
                            $"Unsupported projector stage {state.Stage} for event {state.EventId}.")
                    };
                    EventProjectorMetrics.RecordStage(_projectorName, stage, "completed", stageStarted);
                }
                catch
                {
                    EventProjectorMetrics.RecordStage(_projectorName, stage, "failed", stageStarted);
                    throw;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await TryReleaseAsync(state, executionToken, ex, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            EventProjectorMetrics.WorkerAvailable(_projectorName);
        }

        return EventProjectorDeliveryResult.Completed;
    }

    Task<EventProjectorExecutionStateReadModel?> ClaimAsync(EventProjectorLease lease, CancellationToken cancellationToken)
    {
        var started = EventProjectorMetrics.GetAcquireTimestamp();
        return started == 0 ? _eventSource.TryClaimEventProjectorExecutionAsync(lease, cancellationToken)
            : ClaimMeasuredAsync(lease, cancellationToken, started);
    }

    async Task<EventProjectorExecutionStateReadModel?> ClaimMeasuredAsync(EventProjectorLease lease, CancellationToken cancellationToken, long started)
    {
        var outcome = "failed";
        try
        {
            var result = await _eventSource.TryClaimEventProjectorExecutionAsync(lease, cancellationToken).ConfigureAwait(false);
            outcome = result is null ? "not-acquired" : "acquired"; return result;
        }
        finally { EventProjectorMetrics.RecordAcquire(_projectorName, "claim", outcome, started); }
    }

    public async Task<EventProjectorDeliveryResult> TerminalizeUnregisteredAsync(
        IEvent domainEvent,
        CancellationToken cancellationToken = default)
    {
        var state = await _eventSource.GetEventProjectorExecutionStateAsync(
            new EventProjectorIdentity(domainEvent.EventId, _projectorName), cancellationToken).ConfigureAwait(false);
        if (state is null || IsTerminal(state))
            return EventProjectorDeliveryResult.Completed;

        var executionToken = Guid.NewGuid();
        state = await ClaimAsync(
            new EventProjectorLease(domainEvent.EventId, _projectorName, executionToken,
                DateTime.UtcNow, _options.ClaimLeaseDuration),
            cancellationToken).ConfigureAwait(false);
        if (state is null)
            return await HandleClaimNotAcquiredAsync(
                domainEvent.EventId, DateTime.UtcNow, cancellationToken).ConfigureAwait(false);

        _ = await TerminalizeAsync(
            state,
            executionToken,
            EventProjectorOutcomeType.Failed,
            state.LastCompletedStage,
            $"Event type '{domainEvent.GetType().FullName}' is not registered by projector '{_projectorName}'.",
            "unregistered-source-event",
            cancellationToken).ConfigureAwait(false);
        return EventProjectorDeliveryResult.Completed;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Keep the stage transition, claim fencing and cleanup together so the transaction and error boundary remain reviewable as one operation.")]
    public async Task<EventProjectorDeliveryResult> HandleMaximumAttemptsAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        var state = await _eventSource.GetEventProjectorExecutionStateAsync(
            new EventProjectorIdentity(domainEvent.EventId, _projectorName), cancellationToken).ConfigureAwait(false);
        if (state is null || IsTerminal(state))
            return EventProjectorDeliveryResult.Completed;
        if (state.RetryCount < _options.MaximumReplayAttempts)
            return EventProjectorDeliveryResult.Deferred("failure-budget-not-exhausted");

        var executionToken = Guid.NewGuid();
        state = await ClaimAsync(
            new EventProjectorLease(domainEvent.EventId, _projectorName, executionToken,
                DateTime.UtcNow, _options.ClaimLeaseDuration),
            cancellationToken).ConfigureAwait(false);
        if (state is null)
            return await HandleClaimNotAcquiredAsync(
                domainEvent.EventId, DateTime.UtcNow, cancellationToken).ConfigureAwait(false);

        var errorMessage = $"Maximum {_options.MaximumReplayAttempts} attempts reached for event {domainEvent.EventId} of type {domainEvent.GetType().Name}.";
        if (!_options.TransactionalOutboxEnabled || !descriptor.PublishTerminalEvent)
        {
            _ = await TerminalizeAsync(
                state,
                executionToken,
                EventProjectorOutcomeType.Failed,
                state.LastCompletedStage,
                errorMessage,
                "maximum-attempts-reached",
                cancellationToken).ConfigureAwait(false);
            return EventProjectorDeliveryResult.Completed;
        }

        IErrorEvent? failedEvent;
        try
        {
            failedEvent = descriptor.FailedEventFactory(domainEvent, new InvalidOperationException(errorMessage));
        }
        catch (Exception ex)
        {
            _ = await TerminalizeAsync(state, executionToken, EventProjectorOutcomeType.Failed,
                state.LastCompletedStage, ex.ToString(), "failed-event-conversion", cancellationToken).ConfigureAwait(false);
            return EventProjectorDeliveryResult.Completed;
        }
        if (failedEvent is null)
        {
            _ = await TerminalizeAsync(state, executionToken, EventProjectorOutcomeType.Failed,
                state.LastCompletedStage, "The failure-event factory returned null.", "failed-event-conversion", cancellationToken).ConfigureAwait(false);
            return EventProjectorDeliveryResult.Completed;
        }

        _ = await TerminalizeWithOutboxAsync(
            state,
            executionToken,
            EventProjectorOutcomeType.Failed,
            state.LastCompletedStage,
            failedEvent,
            EventProjectorEffectKind.FailedPublication,
            errorMessage,
            "maximum-attempts-reached",
            cancellationToken).ConfigureAwait(false);
        return EventProjectorDeliveryResult.Completed;
    }

    async Task<EventProjectorExecutionStateReadModel> PublishProcessingAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        CancellationToken cancellationToken)
    {
        if (descriptor.PublishProcessingEvent && _options.TransactionalOutboxEnabled)
        {
            return await TransitionWithOutboxAsync(
                state,
                executionToken,
                StageAfterProcessing(descriptor),
                EventProjectorStageType.PublishProcessingEvent,
                domainEvent,
                EventProjectorEffectKind.ProcessingPublication,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        if (descriptor.PublishProcessingEvent)
            await _publishAsync(domainEvent, cancellationToken).ConfigureAwait(false);
        return await TransitionAsync(
            state,
            executionToken,
            StageAfterProcessing(descriptor),
            EventProjectorStageType.PublishProcessingEvent,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    async Task<EventProjectorExecutionStateReadModel> ApplyProjectionAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        CancellationToken cancellationToken)
    {
        var context = new ProjectionExecutionContext(
            _projectorName,
            state.EventId,
            state.EventStreamId,
            new EventProjectorEffectIdentity(
                _projectorName,
                state.EventId,
                EventProjectorEffectKind.TargetProjection),
            executionToken,
            descriptor.IdempotencyStrategy,
            cancellationToken,
            state.StreamVersion);
        var result = await descriptor.ApplyAsync(domainEvent, context).ConfigureAwait(false);
        if (result is null) throw new InvalidOperationException("Projection returned no apply result.");
        EventProjectorMetrics.RecordEvent(_projectorName, result.Outcome switch
        {
            EventProjectionApplyOutcome.Applied => "applied",
            EventProjectionApplyOutcome.AlreadyApplied => "already-applied",
            EventProjectionApplyOutcome.Superseded => "superseded",
            _ => "apply-failed"
        });

        if (result.Outcome == EventProjectionApplyOutcome.Superseded)
        {
            return await TerminalizeAsync(
                state,
                executionToken,
                EventProjectorOutcomeType.Superseded,
                EventProjectorStageType.ApplyProjection,
                result.ErrorMessage,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (result.Success && !descriptor.PublishTerminalEvent &&
            !(descriptor.PublishProcessingEvent && descriptor.PublishProcessingAfterApply))
        {
            return await TerminalizeAsync(
                state,
                executionToken,
                EventProjectorOutcomeType.Completed,
                EventProjectorStageType.ApplyProjection,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return await TransitionAsync(
            state,
            executionToken,
            StageAfterApply(result.Success, descriptor),
            EventProjectorStageType.ApplyProjection,
            result.ErrorMessage,
            cancellationToken).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async Task<EventProjectorExecutionStateReadModel> PublishCompletedAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        CancellationToken cancellationToken)
    {
        ICompleteEvent? completedEvent;
        try
        {
            completedEvent = descriptor.CompletedEventFactory(domainEvent);
        }
        catch (Exception ex)
        {
            return await TerminalizeAsync(state, executionToken, EventProjectorOutcomeType.Failed,
                EventProjectorStageType.ApplyProjection, ex.ToString(), "completed-event-conversion", cancellationToken).ConfigureAwait(false);
        }
        if (completedEvent is null)
        {
            return await TerminalizeAsync(state, executionToken, EventProjectorOutcomeType.Failed,
                EventProjectorStageType.ApplyProjection, "The completion-event factory returned null.",
                "completed-event-conversion", cancellationToken).ConfigureAwait(false);
        }
        if (_options.TransactionalOutboxEnabled)
        {
            return await TerminalizeWithOutboxAsync(
                state,
                executionToken,
                EventProjectorOutcomeType.Completed,
                EventProjectorStageType.PublishCompletedEvent,
                completedEvent,
                EventProjectorEffectKind.CompletedPublication,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        await _publishAsync(completedEvent, cancellationToken).ConfigureAwait(false);
        return await TerminalizeAsync(
            state,
            executionToken,
            EventProjectorOutcomeType.Completed,
            EventProjectorStageType.PublishCompletedEvent,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async Task<EventProjectorExecutionStateReadModel> PublishFailedAsync(
        IEvent domainEvent,
        EventProjectionDescriptor descriptor,
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        CancellationToken cancellationToken)
    {
        var failure = new InvalidOperationException(state.ErrorMessage);
        IErrorEvent? failedEvent;
        try
        {
            failedEvent = descriptor.FailedEventFactory(domainEvent, failure);
        }
        catch (Exception ex)
        {
            return await TerminalizeAsync(state, executionToken, EventProjectorOutcomeType.Failed,
                EventProjectorStageType.ApplyProjection, ex.ToString(), "failed-event-conversion", cancellationToken).ConfigureAwait(false);
        }
        if (failedEvent is null)
        {
            return await TerminalizeAsync(
                state,
                executionToken,
                EventProjectorOutcomeType.Failed,
                EventProjectorStageType.ApplyProjection,
                "The failure-event factory returned null.",
                "failed-event-conversion",
                cancellationToken).ConfigureAwait(false);
        }

        if (_options.TransactionalOutboxEnabled)
        {
            return await TerminalizeWithOutboxAsync(
                state,
                executionToken,
                EventProjectorOutcomeType.Failed,
                EventProjectorStageType.PublishFailedEvent,
                failedEvent,
                EventProjectorEffectKind.FailedPublication,
                state.ErrorMessage,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await _publishAsync(failedEvent, cancellationToken).ConfigureAwait(false);
        return await TerminalizeAsync(
            state,
            executionToken,
            EventProjectorOutcomeType.Failed,
            EventProjectorStageType.PublishFailedEvent,
            state.ErrorMessage,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    async Task<EventProjectorExecutionStateReadModel> TransitionAsync(
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        EventProjectorStageType nextStage,
        EventProjectorStageType lastCompletedStage,
        string errorMessage = "",
        CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        return await _eventSource.TransitionQualifiedExecutionAsync(
            new EventProjectorStateTransition(
                state.EventId,
                state.ProjectorName,
                executionToken,
                state.Revision,
                state.Stage,
                nextStage,
                EventProjectorOutcomeType.Processing,
                lastCompletedStage,
                state.RetryCount,
                ErrorMessage: errorMessage),
            nowUtc,
            cancellationToken).ConfigureAwait(false)
            ?? throw LostFence(state);
    }

    async Task<EventProjectorExecutionStateReadModel> TerminalizeAsync(
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        EventProjectorOutcomeType outcome,
        EventProjectorStageType lastCompletedStage,
        string errorMessage = "",
        string blockedReason = "",
        CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        var terminal = await _eventSource.TerminalizeQualifiedExecutionAsync(
            new EventProjectorStateTransition(
                state.EventId,
                state.ProjectorName,
                executionToken,
                state.Revision,
                state.Stage,
                EventProjectorStageType.Completed,
                outcome,
                lastCompletedStage,
                state.RetryCount,
                LastErrorAtUtc: outcome == EventProjectorOutcomeType.Failed ? nowUtc : null,
                ErrorMessage: errorMessage,
                BlockedReason: blockedReason),
            nowUtc,
            cancellationToken).ConfigureAwait(false)
            ?? throw LostFence(state);
        RecordTerminalOutcome(outcome, blockedReason);
        return terminal;
    }

    async Task<EventProjectorExecutionStateReadModel> TransitionWithOutboxAsync(
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        EventProjectorStageType nextStage,
        EventProjectorStageType lastCompletedStage,
        IEvent publication,
        EventProjectorEffectKind effectKind,
        string errorMessage = "",
        CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        var transition = new EventProjectorStateTransition(
            state.EventId,
            state.ProjectorName,
            executionToken,
            state.Revision,
            state.Stage,
            nextStage,
            EventProjectorOutcomeType.Processing,
            lastCompletedStage,
            state.RetryCount,
            ErrorMessage: errorMessage);
        TomasAI.IFM.Shared.EventModelActor.MessageOrigins.ForPublication(publication, BusinessClock);
        var message = EventProjectorOutboxSerializer.Serialize(
            publication,
            new EventProjectorEffectIdentity(_projectorName, state.EventId, effectKind));
        var staged = replayEffects?.PrepareEffect(message.Origin, "projector-outbox/" + message.MessageId,
            EventProjectorOutboxSerializer.ReplayPayloadHash(message.EventTypeName, message.EventPayload));
        var result = await _eventSource.TransitionQualifiedExecutionWithOutboxAsync(
            transition, message, nowUtc, cancellationToken).ConfigureAwait(false);
        if (result is null) { staged?.ConfirmRolledBack(); throw LostFence(state); }
        staged?.ConfirmCommitted();
        _signalOutbox();
        return result;
    }

    async Task<EventProjectorExecutionStateReadModel> TerminalizeWithOutboxAsync(
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        EventProjectorOutcomeType outcome,
        EventProjectorStageType lastCompletedStage,
        IEvent publication,
        EventProjectorEffectKind effectKind,
        string errorMessage = "",
        string blockedReason = "",
        CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        var transition = new EventProjectorStateTransition(
            state.EventId,
            state.ProjectorName,
            executionToken,
            state.Revision,
            state.Stage,
            EventProjectorStageType.Completed,
            outcome,
            lastCompletedStage,
            state.RetryCount,
            LastErrorAtUtc: outcome == EventProjectorOutcomeType.Failed ? nowUtc : null,
            ErrorMessage: errorMessage,
            BlockedReason: blockedReason);
        TomasAI.IFM.Shared.EventModelActor.MessageOrigins.ForPublication(publication, BusinessClock);
        var message = EventProjectorOutboxSerializer.Serialize(
            publication,
            new EventProjectorEffectIdentity(_projectorName, state.EventId, effectKind));
        var staged = replayEffects?.PrepareEffect(message.Origin, "projector-outbox/" + message.MessageId,
            EventProjectorOutboxSerializer.ReplayPayloadHash(message.EventTypeName, message.EventPayload));
        var result = await _eventSource.TerminalizeQualifiedExecutionWithOutboxAsync(
            transition, message, nowUtc, cancellationToken).ConfigureAwait(false);
        if (result is null) { staged?.ConfirmRolledBack(); throw LostFence(state); }
        staged?.ConfirmCommitted();
        _signalOutbox();
        RecordTerminalOutcome(outcome, blockedReason);
        return result;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async Task TryReleaseAsync(
        EventProjectorExecutionStateReadModel state,
        Guid executionToken,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (IsTerminal(state))
            return;
        var nowUtc = DateTime.UtcNow;
        var retryCount = state.RetryCount + 1;
        try
        {
            _ = await _eventSource.ReleaseQualifiedExecutionAsync(
                new EventProjectorStateTransition(
                    state.EventId,
                    state.ProjectorName,
                    executionToken,
                    state.Revision,
                    state.Stage,
                    state.Stage,
                    EventProjectorOutcomeType.Retrying,
                    state.LastCompletedStage,
                    retryCount,
                    nowUtc.Add(GetRetryDelay(retryCount)),
                    nowUtc,
                    exception.Message),
                nowUtc,
                cancellationToken).ConfigureAwait(false);
            EventProjectorMetrics.RecordEvent(_projectorName, "retried");
        }
        catch (Exception releaseException)
        {
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write9(_logger, releaseException, nameof(EventProjectorExecutionEngine), nameof(TryReleaseAsync), state.EventId, state.ProjectorName);
        }
    }

    async Task<EventProjectorDeliveryResult> HandleClaimNotAcquiredAsync(
        long eventId,
        DateTime nowUtc,
        CancellationToken cancellationToken,
        EventProjectorExecutionStateReadModel? observedState = null)
    {
        var current = observedState ?? await _eventSource.GetEventProjectorExecutionStateAsync(
            new EventProjectorIdentity(eventId, _projectorName), cancellationToken).ConfigureAwait(false);
        if (current is null || IsTerminal(current))
            return EventProjectorDeliveryResult.Completed;
        if (await _eventSource.HasEarlierUnresolvedEventProjectorExecutionAsync(
                new EventProjectorIdentity(eventId, _projectorName), cancellationToken).ConfigureAwait(false))
        {
            EventProjectorMetrics.RecordEvent(_projectorName, "blocked", "stream-order");
            return EventProjectorDeliveryResult.Deferred("stream-order");
        }
        if (current.ExecutionToken.HasValue && current.LeaseExpiresAtUtc > nowUtc)
        {
            EventProjectorMetrics.RecordEvent(_projectorName, "claim-conflict");
            return EventProjectorDeliveryResult.Completed;
        }
        EventProjectorMetrics.RecordEvent(_projectorName, "claim-deferred");
        return EventProjectorDeliveryResult.Deferred("claim-not-ready");
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1308", Justification = "Published metric outcome labels are existing lowercase telemetry identities.")]
    void RecordTerminalOutcome(EventProjectorOutcomeType outcome, string blockedReason)
    {
        EventProjectorMetrics.RecordEvent(_projectorName, outcome switch
        {
            EventProjectorOutcomeType.Completed => "completed",
            EventProjectorOutcomeType.Superseded => "superseded",
            EventProjectorOutcomeType.Failed when !string.IsNullOrWhiteSpace(blockedReason) => "blocked",
            EventProjectorOutcomeType.Failed => "terminal-failed",
            _ => outcome.ToString().ToLowerInvariant()
        });
    }

    TimeSpan GetRetryDelay(int retryCount)
    {
        var exponent = Math.Clamp(retryCount - 1, 0, 6);
        var milliseconds = _options.InitialReplayDelay.TotalMilliseconds * Math.Pow(2, exponent);
        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, TimeSpan.FromMinutes(2).TotalMilliseconds));
    }

    static EventProjectorStageType StageAfterProcessing(EventProjectionDescriptor descriptor)
    {
        if (!descriptor.PublishProcessingAfterApply) return EventProjectorStageType.ApplyProjection;
        return descriptor.PublishTerminalEvent ? EventProjectorStageType.PublishCompletedEvent : EventProjectorStageType.PersistCompletion;
    }

    static EventProjectorStageType StageAfterApply(bool success, EventProjectionDescriptor descriptor)
    {
        if (!success) return EventProjectorStageType.PublishFailedEvent;
        if (descriptor.PublishProcessingEvent && descriptor.PublishProcessingAfterApply) return EventProjectorStageType.PublishProcessingEvent;
        return descriptor.PublishTerminalEvent ? EventProjectorStageType.PublishCompletedEvent : EventProjectorStageType.PersistCompletion;
    }

    static bool IsTerminal(EventProjectorExecutionStateReadModel state)
        => state.Stage == EventProjectorStageType.Completed
            || state.Outcome is EventProjectorOutcomeType.Completed
                or EventProjectorOutcomeType.Failed
                or EventProjectorOutcomeType.Cancelled
                or EventProjectorOutcomeType.Superseded
                or EventProjectorOutcomeType.AlreadyCompleted;

    static InvalidOperationException LostFence(EventProjectorExecutionStateReadModel state)
        => new($"Projection fence was lost for event {state.EventId}, projector '{state.ProjectorName}', stage {state.Stage}, revision {state.Revision}.");

    static string RequireName(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Name is required.", parameterName);
        return value;
    }
}
