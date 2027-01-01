using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MessagePack;
using MessagePack.Resolvers;
using Newtonsoft.Json;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Framework.Messaging.Nats;

/// <summary>
/// Provides projector-scoped durable processing and replay queues backed by NATS JetStream.
/// </summary>
/// <remarks>
/// <para>
/// Each projector name identifies an independent pair of streams and durable consumers: a process
/// queue for newly enqueued events and a replay queue for events whose initial processing failed.
/// Projector names are normalized for use in NATS resource names by replacing characters other than
/// letters, digits, hyphens, and underscores with underscores.
/// </para>
/// <para>
/// A process message is acknowledged after its handler completes. A typed deferred result makes a
/// durable handoff to the replay stream without treating expected flow control as a failure. If the handler fails, an envelope
/// containing the original event and failure details is first published to the replay stream and the
/// process message is then acknowledged. A failed replay publication or process acknowledgement requests
/// process redelivery without stopping the worker. Stable JetStream message identifiers suppress duplicate
/// process and replay publications within the stream duplicate window. A replay message is negatively
/// acknowledged with the configured delay until it succeeds. At the configured delivery limit, an
/// optional terminal action may complete the failed delivery; without successful terminal handling,
/// the replay message remains unacknowledged and continues to be retried.
/// </para>
/// <para>
/// Calling <see cref="DequeueAsync"/> registers the handler used by both workers without starting them.
/// <see cref="PrepareAsync"/> creates the durable resources, and <see cref="EnqueueAsync"/> can publish while
/// workers remain stopped. After an explicit <see cref="StartAsync"/> call, enqueueing restarts workers that
/// retired after an explicitly configured idle timeout. Production consumers stay subscribed until StopAsync. Instances
/// support concurrent use and maintain isolated state for each projector name.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1711", Justification = "This published actor transport type is an actual queue; retain its public name.")]
public sealed class NatsJSDurableReplayQueue : IDurableReplayQueue, IAsyncDisposable
{
    const int DefaultMaxReplayAttempts = 3;
    static readonly TimeSpan DefaultReplayInterval = TimeSpan.FromSeconds(30);
    // Sparse trading signals must not arrive during consumer retirement and drain.
    // Keep admitted subscriptions waiting until the owning actor explicitly stops them.
    internal static readonly TimeSpan DefaultIdleTimeout = Timeout.InfiniteTimeSpan;

    readonly ConcurrentDictionary<string, ProjectorQueueState> _states = new(StringComparer.Ordinal);
    readonly INatsJSDurableQueueTransport _transport;
    readonly TimeSpan _idleTimeout;
    readonly TimeProvider _businessClock = TimeProvider.System;
    public IReplayDurableEffectTracker? ReplayDurableEffects { get; }
    int _disposed;

    /// <summary>
    /// Initializes a durable replay queue that connects to the NATS server described by
    /// <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The options that provide the NATS server URL.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "The delegating constructor transfers transport ownership to this queue, which disposes its transport in DisposeAsync.")]
    public NatsJSDurableReplayQueue(
        INatsJetStreamConsumerOptions options,
        NatsConnectionManager? connectionManager = null)
        : this(new NatsJSDurableQueueTransport(options, connectionManager), DefaultIdleTimeout)
    {
        _businessClock = NatsRuntimeBinding.Clock(options, null);
        var replay = (options as INatsRuntimeBinding)?.ReplayWork;
        ReplayDurableEffects = replay as IReplayDurableEffectTracker;
        if (replay is not null && ReplayDurableEffects is null)
            throw new InvalidOperationException("REPLAY.DURABLE_EFFECT_TRACKER_REQUIRED");
    }

    /// <summary>
    /// Initializes a durable replay queue with a transport and worker idle timeout.
    /// </summary>
    /// <param name="transport">The transport used to configure queues and exchange messages.</param>
    /// <param name="idleTimeout">
    /// The period without consumed messages after which each background worker stops.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="idleTimeout"/> is less than or equal to <see cref="TimeSpan.Zero"/>.
    /// </exception>
    internal NatsJSDurableReplayQueue(INatsJSDurableQueueTransport transport, TimeSpan idleTimeout,
        IReplayDurableEffectTracker? replayEffects = null, TimeProvider? businessClock = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        if (idleTimeout != Timeout.InfiniteTimeSpan) ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(idleTimeout, TimeSpan.Zero);
        _idleTimeout = idleTimeout;
        ReplayDurableEffects = replayEffects;
        _businessClock = businessClock ?? TimeProvider.System;
    }

    /// <summary>
    /// Creates or updates a projector's durable resources without starting message consumers.
    /// </summary>
    public async Task PrepareAsync(
        string eventProjectorName,
        TimeSpan replayInterval,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(replayInterval, TimeSpan.Zero);

        var state = GetState(eventProjectorName);
        await state.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state.ReplayInterval = replayInterval;
            await EnsurePreparedLockedAsync(eventProjectorName, state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            state.LifecycleGate.Release();
        }
    }

    /// <summary>
    /// Creates or updates the JetStream resources for a projector and starts its process and replay workers.
    /// </summary>
    /// <param name="eventProjectorName">
    /// The logical projector name used to isolate state and derive stream, subject, and consumer names.
    /// </param>
    /// <param name="replayInterval">
    /// The initial delay before a failed replay message is made available for another delivery.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that cancels queue initialization and the workers started by this call.
    /// </param>
    /// <returns>A task that completes when the queue resources and workers have been initialized.</returns>
    /// <remarks>
    /// The replay consumer uses exponential backoff derived from <paramref name="replayInterval"/>, capped
    /// at two minutes. Calling this method again updates the projector's replay interval and is otherwise
    /// idempotent while workers are running.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="replayInterval"/> is less than or equal to <see cref="TimeSpan.Zero"/>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The queue has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is canceled.</exception>
    public async Task StartAsync(
        string eventProjectorName,
        TimeSpan replayInterval,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(replayInterval, TimeSpan.Zero);

        var state = GetState(eventProjectorName);
        await state.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state.ReplayInterval = replayInterval;
            if (state.ProcessMessage is null)
                throw new InvalidOperationException($"No process handler is registered for projector '{eventProjectorName}'.");
            await EnsurePreparedLockedAsync(eventProjectorName, state, cancellationToken).ConfigureAwait(false);
            StartWorkersLocked(eventProjectorName, state);
            ThrowIfWorkerFaulted(state.ProcessWorker);
            ThrowIfWorkerFaulted(state.ReplayWorker);
            state.WorkersEnabled = true;
        }
        catch
        {
            state.WorkersEnabled = false;
            if (state.ProcessCancellation is { } pendingCancellation165) await pendingCancellation165.CancelAsync().ConfigureAwait(false);
            if (state.ReplayCancellation is { } pendingCancellation166) await pendingCancellation166.CancelAsync().ConfigureAwait(false);
            await AwaitStoppedAsync(state.ProcessWorker).ConfigureAwait(false);
            await AwaitStoppedAsync(state.ReplayWorker).ConfigureAwait(false);
            state.DisposeWorkers();
            throw;
        }
        finally
        {
            state.LifecycleGate.Release();
        }
    }

    /// <summary>
    /// Stops the process and replay workers for a projector.
    /// </summary>
    /// <param name="eventProjectorName">The logical name of the projector whose workers should stop.</param>
    /// <param name="cancellationToken">A token that cancels the wait to enter the lifecycle operation.</param>
    /// <returns>A task that completes after both workers have stopped.</returns>
    /// <remarks>
    /// This method does not delete JetStream resources or discard the registered handler and retry
    /// configuration. A subsequent start, dequeue, or enqueue operation restarts the workers. If the
    /// projector has not been initialized, the method completes without performing any work.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is canceled.</exception>
    public async Task StopAsync(string eventProjectorName, CancellationToken cancellationToken = default)
    {
        ValidateProjectorName(eventProjectorName);
        if (Volatile.Read(ref _disposed) != 0)
            return;
        if (!_states.TryGetValue(eventProjectorName, out var state))
            return;

        try
        {
            await state.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;
            state.WorkersEnabled = false;
            if (state.ProcessCancellation is { } pendingCancellation212) await pendingCancellation212.CancelAsync().ConfigureAwait(false);
            if (state.ReplayCancellation is { } pendingCancellation213) await pendingCancellation213.CancelAsync().ConfigureAwait(false);
            await AwaitStoppedAsync(state.ProcessWorker).ConfigureAwait(false);
            await AwaitStoppedAsync(state.ReplayWorker).ConfigureAwait(false);
            state.DisposeWorkers();
        }
        finally
        {
            try
            {
                state.LifecycleGate.Release();
            }
            catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
            {
                // DisposeAsync owns final state cleanup once disposal has started.
            }
        }
    }

    /// <summary>
    /// Serializes and durably publishes a domain event to a projector's process stream.
    /// </summary>
    /// <param name="eventProjectorName">The logical name of the projector that will process the event.</param>
    /// <param name="domainEvent">The domain event to enqueue.</param>
    /// <param name="cancellationToken">
    /// A token that cancels initialization or publication and, when workers are started by this call,
    /// remains linked to those workers.
    /// </param>
    /// <remarks>
    /// This asynchronous method awaits JetStream's publication acknowledgement. It starts inactive
    /// workers before publishing and stores the event's assembly-qualified runtime type in its durable
    /// envelope so that the event can be reconstructed when consumed.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="domainEvent"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The queue has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is canceled.</exception>
    /// <exception cref="InvalidOperationException">
    /// The event type cannot be represented in the durable envelope or the transport cannot initialize the queue.
    /// </exception>
    public async ValueTask EnqueueAsync(
        string eventProjectorName,
        IEvent domainEvent,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        ArgumentNullException.ThrowIfNull(domainEvent);

        var state = GetState(eventProjectorName);
        await EnsurePreparedAsync(eventProjectorName, state, cancellationToken).ConfigureAwait(false);
        if (ReplayDurableEffects is not null) MessageOrigins.ForPublication(domainEvent, _businessClock);
        var payload = Serialize(domainEvent, eventProjectorName);
        var messageId = CreateProcessMessageId(eventProjectorName, domainEvent);
        var staged = ReplayDurableEffects?.PrepareEffect(MessageOrigins.Get(domainEvent),
            ReplayEffectId(eventProjectorName, domainEvent), ReplayPayloadHash(payload));
        await _transport.PublishProcessAsync(eventProjectorName, payload, messageId, cancellationToken)
            .ConfigureAwait(false);
        staged?.ConfirmCommitted();
        if (Volatile.Read(ref state.WorkersEnabled))
            await EnsureWorkersStartedAsync(eventProjectorName, state, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Registers the event handler for a projector without preparing resources or starting workers.
    /// </summary>
    /// <param name="eventProjectorName">The logical name of the projector that owns the handler.</param>
    /// <param name="processMessageFunc">
    /// The asynchronous handler invoked for both newly queued events and replay deliveries.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that cancels handler registration before it completes.
    /// </param>
    /// <returns>
    /// A task that completes after the handler is registered; it does not wait for a message.
    /// </returns>
    /// <remarks>A subsequent call for the same projector replaces the previously registered handler.</remarks>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="processMessageFunc"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The queue has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is canceled.</exception>
    public Task DequeueAsync(
        string eventProjectorName,
        Func<IEvent, Task<EventProjectorDeliveryResult>> processMessageFunc,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        ArgumentNullException.ThrowIfNull(processMessageFunc);
        cancellationToken.ThrowIfCancellationRequested();

        var state = GetState(eventProjectorName);
        state.ProcessMessage = processMessageFunc;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Registers the action invoked when a replay message reaches its maximum delivery count.
    /// </summary>
    /// <param name="eventProjectorName">The logical name of the projector whose action is configured.</param>
    /// <param name="maxAttemptsReachedFunc">The asynchronous terminal action to invoke with the failed event.</param>
    /// <param name="overwrite">
    /// <see langword="true"/> to replace any existing action; <see langword="false"/> to set the action only
    /// when one has not already been registered.
    /// </param>
    /// <remarks>
    /// A completed result acknowledges the replay message. A deferred result requests redelivery without
    /// consuming another projector failure attempt. If the action fails unexpectedly, the message remains
    /// available for retry.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="maxAttemptsReachedFunc"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The queue has been disposed.</exception>
    public void SetMaxAttemptsReachedAction(
        string eventProjectorName,
        Func<IEvent, Task<EventProjectorDeliveryResult>> maxAttemptsReachedFunc,
        bool overwrite = true)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        ArgumentNullException.ThrowIfNull(maxAttemptsReachedFunc);
        var state = GetState(eventProjectorName);
        if (overwrite)
            state.MaxAttemptsReached = maxAttemptsReachedFunc;
        else
            Interlocked.CompareExchange(ref state.MaxAttemptsReached, maxAttemptsReachedFunc, null);
    }

    /// <summary>
    /// Sets the maximum number of deliveries allowed for replay messages belonging to a projector.
    /// </summary>
    /// <param name="eventProjectorName">The logical name of the projector whose delivery limit is configured.</param>
    /// <param name="maxReplayAttemps">The maximum replay delivery count. The minimum value is one.</param>
    /// <param name="overwrite">
    /// <see langword="true"/> to replace the current value; <see langword="false"/> to replace it only while
    /// it still has the default value of three.
    /// </param>
    /// <remarks>
    /// The setting takes effect in worker logic immediately. The JetStream consumer configuration is updated
    /// the next time queue initialization runs, such as when workers are restarted.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxReplayAttemps"/> is less than one.</exception>
    /// <exception cref="ObjectDisposedException">The queue has been disposed.</exception>
    public void SetMaxReplayAttemps(string eventProjectorName, int maxReplayAttemps, bool overwrite = true)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        if (maxReplayAttemps < 1)
            throw new ArgumentOutOfRangeException(nameof(maxReplayAttemps), "Maximum replay attempts must be at least one.");

        var state = GetState(eventProjectorName);
        if (overwrite)
            Volatile.Write(ref state.MaxReplayAttempts, maxReplayAttemps);
        else
            Interlocked.CompareExchange(ref state.MaxReplayAttempts, maxReplayAttemps, DefaultMaxReplayAttempts);
    }

    /// <summary>
    /// Gets the configured maximum replay delivery count for a projector.
    /// </summary>
    /// <param name="eventProjectorName">The logical name of the projector whose delivery limit is returned.</param>
    /// <returns>The configured limit, or three when the projector has not previously been configured.</returns>
    /// <exception cref="ArgumentException"><paramref name="eventProjectorName"/> is empty or whitespace.</exception>
    /// <exception cref="ObjectDisposedException">The queue has been disposed.</exception>
    public int GetMaxReplayAttemps(string eventProjectorName)
    {
        ThrowIfDisposed();
        ValidateProjectorName(eventProjectorName);
        return Volatile.Read(ref GetState(eventProjectorName).MaxReplayAttempts);
    }

    async Task EnsurePreparedAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        CancellationToken cancellationToken)
    {
        await state.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsurePreparedLockedAsync(eventProjectorName, state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            state.LifecycleGate.Release();
        }
    }

    async Task EnsureWorkersStartedAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        CancellationToken cancellationToken)
    {
        await state.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!state.WorkersEnabled)
                return;
            if (state.ProcessMessage is null)
                throw new InvalidOperationException($"No process handler is registered for projector '{eventProjectorName}'.");
            await EnsurePreparedLockedAsync(eventProjectorName, state, cancellationToken).ConfigureAwait(false);
            // A cancelling worker is no longer a usable consumer, even while cleanup is running.
            if (state.ProcessCancellation?.IsCancellationRequested == true)
                await AwaitStoppedAsync(state.ProcessWorker).ConfigureAwait(false);
            if (state.ReplayCancellation?.IsCancellationRequested == true)
                await AwaitStoppedAsync(state.ReplayWorker).ConfigureAwait(false);
            StartWorkersLocked(eventProjectorName, state);
        }
        finally
        {
            state.LifecycleGate.Release();
        }
    }

    async Task EnsurePreparedLockedAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        CancellationToken cancellationToken)
    {
        if (state.IsPrepared
            && state.PreparedReplayInterval == state.ReplayInterval
            && state.PreparedMaxReplayAttempts == state.MaxReplayAttempts)
            return;

        var settings = CreateSettings(eventProjectorName, state.ReplayInterval, state.MaxReplayAttempts);
        await _transport.EnsureQueueAsync(eventProjectorName, settings, cancellationToken).ConfigureAwait(false);
        state.PreparedReplayInterval = state.ReplayInterval;
        state.PreparedMaxReplayAttempts = state.MaxReplayAttempts;
        state.IsPrepared = true;
    }

    void StartWorkersLocked(string eventProjectorName, ProjectorQueueState state)
    {
        if (state.ProcessWorker is null || state.ProcessWorker.IsCompleted)
        {
            state.ProcessCancellation?.Dispose();
            state.ProcessCancellation = new CancellationTokenSource();
            state.ProcessCancellation.CancelAfter(_idleTimeout);
            state.ProcessWorker = RunProcessWorkerAsync(eventProjectorName, state, state.ProcessCancellation);
        }

        if (state.ReplayWorker is null || state.ReplayWorker.IsCompleted)
        {
            state.ReplayCancellation?.Dispose();
            state.ReplayCancellation = new CancellationTokenSource();
            state.ReplayCancellation.CancelAfter(_idleTimeout);
            state.ReplayWorker = RunReplayWorkerAsync(eventProjectorName, state, state.ReplayCancellation);
        }
    }

    static void ThrowIfWorkerFaulted(Task? worker)
    {
        if (worker?.IsFaulted == true)
            worker.GetAwaiter().GetResult();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task RunProcessWorkerAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        CancellationTokenSource idleCancellation)
    {
        // Each queued delivery supplies its own parent, never the worker's startup context.
        Activity.Current = null;
        try
        {
            await foreach (var message in _transport.ConsumeProcessAsync(eventProjectorName, idleCancellation.Token)
                .ConfigureAwait(false))
            {
                ResetIdleTimeout(idleCancellation);
                using var trace = message.TraceContext != default
                    ? ActorTrace.Source.StartActivity("projector.process", ActivityKind.Consumer, message.TraceContext)
                    : null;
                IReplayStagedEffect? staged = null;
                try
                {
                    var domainEvent = Deserialize(message.Data);
                    staged = ClaimReplayEffect(eventProjectorName, domainEvent, message.Data);
                    using var replayContext = staged?.EnterDispatchContext();
                    var handler = state.ProcessMessage
                        ?? throw new InvalidOperationException($"No process handler is registered for projector '{eventProjectorName}'.");
                    var result = await handler(domainEvent).ConfigureAwait(false);
                    if (result.IsDeferred)
                    {
                        await MoveDeferredToReplayOrRequestRedeliveryAsync(
                                eventProjectorName, state, message, idleCancellation.Token)
                            .ConfigureAwait(false);
                        ResetIdleTimeout(idleCancellation);
                        continue;
                    }
                }
                catch (OperationCanceledException) when (idleCancellation.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    await MoveToReplayOrRequestRedeliveryAsync(
                        eventProjectorName,
                        state,
                        message,
                        ex,
                        idleCancellation.Token).ConfigureAwait(false);
                    ResetIdleTimeout(idleCancellation);
                    continue;
                }

                if (await AcknowledgeOrRequestRedeliveryAsync(message, state.ReplayInterval, idleCancellation.Token)
                    .ConfigureAwait(false)) staged?.ConfirmDispatched();
                ResetIdleTimeout(idleCancellation);
            }
        }
        catch (OperationCanceledException) when (idleCancellation.IsCancellationRequested)
        { /* Expected cancellation or nonfatal diagnostic failure; preserve the primary operation outcome. */ }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task MoveDeferredToReplayOrRequestRedeliveryAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        INatsJSDurableMessage message,
        CancellationToken cancellationToken)
    {
        try
        {
            // A delayed NAK still occupies a process consumer acknowledgement slot. Enough
            // blocked events can therefore prevent unrelated streams from being delivered.
            await _transport.PublishReplayAsync(
                    eventProjectorName,
                    message.Data,
                    CreateReplayMessageId(eventProjectorName, message.Data),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            await RequestRedeliveryAsync(message, state.ReplayInterval, cancellationToken).ConfigureAwait(false);
            return;
        }

        await AcknowledgeOrRequestRedeliveryAsync(message, state.ReplayInterval, cancellationToken)
            .ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task MoveToReplayOrRequestRedeliveryAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        INatsJSDurableMessage message,
        Exception exception,
        CancellationToken cancellationToken)
    {
        try
        {
            var replayPayload = MarkFailed(message.Data, exception);
            var messageId = CreateReplayMessageId(eventProjectorName, message.Data);
            await _transport.PublishReplayAsync(eventProjectorName, replayPayload, messageId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            await RequestRedeliveryAsync(message, state.ReplayInterval, cancellationToken).ConfigureAwait(false);
            return;
        }

        await AcknowledgeOrRequestRedeliveryAsync(message, state.ReplayInterval, cancellationToken)
            .ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    static async Task<bool> AcknowledgeOrRequestRedeliveryAsync(
        INatsJSDurableMessage message,
        TimeSpan redeliveryDelay,
        CancellationToken cancellationToken)
    {
        try
        {
            await message.AckAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            await RequestRedeliveryAsync(message, redeliveryDelay, cancellationToken).ConfigureAwait(false);
            return false;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    static async Task RequestRedeliveryAsync(
        INatsJSDurableMessage message,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        try
        {
            await message.NakAsync(delay, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Leaving the message unacknowledged lets JetStream redeliver it after the acknowledgement wait.
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task RunReplayWorkerAsync(
        string eventProjectorName,
        ProjectorQueueState state,
        CancellationTokenSource idleCancellation)
    {
        Activity.Current = null;
        try
        {
            await foreach (var message in _transport.ConsumeReplayAsync(eventProjectorName, idleCancellation.Token)
                .ConfigureAwait(false))
            {
                ResetIdleTimeout(idleCancellation);
                using var trace = message.TraceContext != default
                    ? ActorTrace.Source.StartActivity("projector.replay", ActivityKind.Consumer, message.TraceContext)
                    : null;
                IEvent domainEvent;
                IReplayStagedEffect? staged = null;
                try
                {
                    domainEvent = Deserialize(message.Data);
                    staged = ClaimReplayEffect(eventProjectorName, domainEvent, message.Data);
                }
                catch (OperationCanceledException) when (idleCancellation.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    await message.NakAsync(
                        GetReplayDelay(state.ReplayInterval, message.DeliveryCount),
                        idleCancellation.Token).ConfigureAwait(false);
                    ResetIdleTimeout(idleCancellation);
                    continue;
                }
                try
                {
                    using var replayContext = staged?.EnterDispatchContext();
                    var handler = state.ProcessMessage
                        ?? throw new InvalidOperationException($"No replay handler is registered for projector '{eventProjectorName}'.");
                    var result = await handler(domainEvent).ConfigureAwait(false);
                    if (result.IsDeferred)
                    {
                        await message.NakAsync(
                            GetReplayDelay(state.ReplayInterval, message.DeliveryCount),
                            idleCancellation.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        await message.AckAsync(idleCancellation.Token).ConfigureAwait(false);
                        staged?.ConfirmDispatched();
                    }
                }
                catch (OperationCanceledException) when (idleCancellation.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    if (message.DeliveryCount >= (ulong)Volatile.Read(ref state.MaxReplayAttempts))
                    {
                        var maxAttemptsReached = state.MaxAttemptsReached;
                        if (maxAttemptsReached is null)
                        {
                            await message.NakAsync(
                                GetReplayDelay(state.ReplayInterval, message.DeliveryCount),
                                idleCancellation.Token).ConfigureAwait(false);
                            continue;
                        }
                        try
                        {
                            using var replayContext = staged?.EnterDispatchContext();
                            var result = await maxAttemptsReached(domainEvent).ConfigureAwait(false);
                            if (result.IsDeferred)
                            {
                                await message.NakAsync(
                                    GetReplayDelay(state.ReplayInterval, message.DeliveryCount),
                                    idleCancellation.Token).ConfigureAwait(false);
                            }
                            else
                            {
                                await message.AckAsync(idleCancellation.Token).ConfigureAwait(false);
                                staged?.ConfirmDispatched();
                            }
                        }
                        catch
                        {
                            await message.NakAsync(
                                GetReplayDelay(state.ReplayInterval, message.DeliveryCount),
                                idleCancellation.Token).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        await message.NakAsync(
                            GetReplayDelay(state.ReplayInterval, message.DeliveryCount),
                            idleCancellation.Token).ConfigureAwait(false);
                    }
                }
                ResetIdleTimeout(idleCancellation);
            }
        }
        catch (OperationCanceledException) when (idleCancellation.IsCancellationRequested)
        { /* Expected cancellation or nonfatal diagnostic failure; preserve the primary operation outcome. */ }
    }

    void ResetIdleTimeout(CancellationTokenSource source)
    {
        if (!source.IsCancellationRequested)
            source.CancelAfter(_idleTimeout);
    }

    ProjectorQueueState GetState(string eventProjectorName) =>
        _states.GetOrAdd(eventProjectorName, static _ => new ProjectorQueueState());

    static NatsJSDurableQueueSettings CreateSettings(
        string eventProjectorName,
        TimeSpan replayInterval,
        int maxReplayAttempts)
    {
        var safeName = new string(eventProjectorName
            .Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_')
            .ToArray());
        var prefix = $"ifm.projector.{safeName}";
        var names = new NatsJSDurableQueueNames(
            $"IFM_{safeName}_PROCESS",
            $"{prefix}.process",
            $"{safeName}-process-worker",
            $"IFM_{safeName}_REPLAY",
            $"{prefix}.replay",
            $"{safeName}-replay-worker");
        var backoff = Enumerable.Range(0, maxReplayAttempts)
            .Select(attempt => TimeSpan.FromTicks(Math.Min(
                replayInterval.Ticks * (1L << Math.Min(attempt, 6)),
                TimeSpan.FromMinutes(2).Ticks)))
            .ToArray();
        return new NatsJSDurableQueueSettings(names, replayInterval, maxReplayAttempts, backoff);
    }

    static TimeSpan GetReplayDelay(TimeSpan initialDelay, ulong deliveryCount)
    {
        var exponent = Math.Clamp((int)Math.Min(deliveryCount - 1, 6), 0, 6);
        return TimeSpan.FromTicks(Math.Min(
            initialDelay.Ticks * (1L << exponent),
            TimeSpan.FromMinutes(2).Ticks));
    }

    static byte[] Serialize(IEvent domainEvent, string eventProjectorName)
    {
        var eventType = domainEvent.GetType();
        var envelope = new DurableEventEnvelope(
            2,
            eventProjectorName,
            EventWriteIdentityRegistry.Default.GetIdentity(eventType).EventTypeName,
            MessagePackSerializer.Serialize(eventType, domainEvent, MessagePackOptions),
            DurablePayloadFormat.MessagePack,
            DateTimeOffset.UtcNow,
            null,
            null,
            MessageOriginJson.Serialize(MessageOrigins.Get(domainEvent)));
        var payload = MessagePackSerializer.Serialize(envelope, MessagePackOptions);
        // The durable store owns its byte[] independently of NATS and process lifetime.
        // Both the typed event and its envelope therefore require stable managed arrays.
        NatsMessagingMetrics.RecordDurablePayloadAllocations(2);
        return payload;
    }

    static string CreateProcessMessageId(string eventProjectorName, IEvent domainEvent)
    {
        var eventIdentity = domainEvent.EventId > 0
            ? $"event-{domainEvent.EventId.ToString(CultureInfo.InvariantCulture)}"
            : $"id-{domainEvent.Id:N}";
        var identity = $"{eventProjectorName}:process:{eventIdentity}";
        var origin = MessageOrigins.Get(domainEvent);
        // Fresh isolated ledgers can produce equal event numbers in one resident
        // transport namespace. Retries within the same original Run retain one key.
        return origin is { RunId: { } run, Generation: { } generation }
            ? $"run-{run:N}:generation-{generation:N}:{identity}"
            : identity;
    }

    static string CreateReplayMessageId(string eventProjectorName, byte[] processPayload) =>
        $"{eventProjectorName}:replay:{Convert.ToHexString(SHA256.HashData(processPayload))}";

    static string ReplayEffectId(string projector, IEvent value) => "projector-queue/" + CreateProcessMessageId(projector, value);
    IReplayStagedEffect? ClaimReplayEffect(string projector, IEvent value, byte[] payload) =>
        ReplayDurableEffects?.ClaimCommittedEffect(MessageOrigins.Get(value), ReplayEffectId(projector, value), ReplayPayloadHash(payload));
    static string ReplayPayloadHash(byte[] payload)
    {
        var envelope = DeserializeEnvelope(payload);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(envelope.EventType + "\0" + (byte)envelope.PayloadFormat + "\0"));
        hash.AppendData(envelope.EventPayload);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // Reuse successful type resolution across process/replay deliveries. Invalid types are never cached.
    static readonly ConcurrentDictionary<string, Type> EventTypes = new(StringComparer.Ordinal);

    static IEvent Deserialize(byte[] payload)
    {
        var envelope = DeserializeEnvelope(payload);
        var eventType = EventTypes.GetOrAdd(envelope.EventType, static name =>
        {
            Type type;
            try { type = EventTypeRegistry.Default.ResolveRequired(name); }
            catch (InvalidDataException error) { throw new InvalidOperationException($"Envelope type '{name}' does not implement {nameof(IEvent)}.", error); }
            if (!typeof(IEvent).IsAssignableFrom(type))
                throw new InvalidOperationException($"Envelope type '{type}' does not implement {nameof(IEvent)}.");
            return type;
        });
        object? domainEvent = envelope.PayloadFormat switch
        {
            DurablePayloadFormat.MessagePack => MessagePackSerializer.Deserialize(
                eventType,
                envelope.EventPayload,
                MessagePackOptions),
            DurablePayloadFormat.Json => JsonConvert.DeserializeObject(
                Encoding.UTF8.GetString(envelope.EventPayload),
                eventType,
                JsonSerializerSettings),
            _ => throw new InvalidOperationException($"Unsupported durable payload format '{envelope.PayloadFormat}'.")
        };
        return MessageOrigins.Restore((IEvent)(domainEvent
            ?? throw new InvalidOperationException($"Could not deserialize event type '{eventType}'.")),
            MessageOriginJson.Deserialize(envelope.MessageOriginJson));
    }

    static byte[] MarkFailed(byte[] payload, Exception exception)
    {
        var envelope = DeserializeEnvelope(payload) with
        {
            FailedAtUtc = DateTimeOffset.UtcNow,
            ErrorMessage = exception.Message
        };
        var failedPayload = MessagePackSerializer.Serialize(envelope, MessagePackOptions);
        NatsMessagingMetrics.RecordDurablePayloadAllocations(1);
        return failedPayload;
    }

    static DurableEventEnvelope DeserializeEnvelope(byte[] payload)
    {
        if (LooksLikeJson(payload))
        {
            var legacy = JsonConvert.DeserializeObject<LegacyDurableEventEnvelope>(
                Encoding.UTF8.GetString(payload),
                JsonSerializerSettings)
                ?? throw new InvalidOperationException("The legacy durable event envelope is invalid.");
            return new DurableEventEnvelope(
                1,
                legacy.EventProjectorName,
                legacy.EventType,
                Encoding.UTF8.GetBytes(legacy.EventJson),
                DurablePayloadFormat.Json,
                legacy.EnqueuedAtUtc,
                legacy.FailedAtUtc,
                legacy.ErrorMessage);
        }

        return MessagePackSerializer.Deserialize<DurableEventEnvelope>(payload, MessagePackOptions)
            ?? throw new InvalidOperationException("The durable event envelope is invalid.");
    }

    static bool LooksLikeJson(ReadOnlySpan<byte> payload)
    {
        foreach (var value in payload)
        {
            if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                continue;
            return value is (byte)'{' or (byte)'[';
        }
        return false;
    }

    static readonly MessagePackSerializerOptions MessagePackOptions =
        MessagePackSerializerOptions.Standard
            .WithResolver(ContractlessStandardResolverAllowPrivate.Instance)
            .WithCompression(MessagePackCompression.Lz4BlockArray);

    static readonly JsonSerializerSettings JsonSerializerSettings = new()
    {
        ConstructorHandling = ConstructorHandling.AllowNonPublicDefaultConstructor
    };

    static void ValidateProjectorName(string eventProjectorName)
    {
        if (string.IsNullOrWhiteSpace(eventProjectorName))
            throw new ArgumentException("An event projector name is required.", nameof(eventProjectorName));
    }

    static async Task AwaitStoppedAsync(Task? worker)
    {
        if (worker is null)
            return;
        try
        {
            await worker.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        { /* Expected cancellation or nonfatal diagnostic failure; preserve the primary operation outcome. */ }
    }

    void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    /// <summary>
    /// Asynchronously stops all workers and releases the underlying NATS transport.
    /// </summary>
    /// <returns>A value task that completes when all owned asynchronous resources have been released.</returns>
    /// <remarks>This method is idempotent. It does not delete streams or consumers from JetStream.</remarks>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        foreach (var state in _states.Values)
        {
            if (state.ProcessCancellation is { } pendingCancellation909) await pendingCancellation909.CancelAsync().ConfigureAwait(false);
            if (state.ReplayCancellation is { } pendingCancellation910) await pendingCancellation910.CancelAsync().ConfigureAwait(false);
        }
        await Task.WhenAll(_states.Values.SelectMany(state => new[] { state.ProcessWorker, state.ReplayWorker })
            .Where(task => task is not null)!
            .Cast<Task>()).ConfigureAwait(false);
        foreach (var state in _states.Values)
            state.Dispose();
        await _transport.DisposeAsync().ConfigureAwait(false);
    }

    enum DurablePayloadFormat : byte
    {
        Json = 1,
        MessagePack = 2
    }

    sealed record DurableEventEnvelope(
        byte Version,
        string EventProjectorName,
        string EventType,
        byte[] EventPayload,
        DurablePayloadFormat PayloadFormat,
        DateTimeOffset EnqueuedAtUtc,
        DateTimeOffset? FailedAtUtc,
        string? ErrorMessage,
        string? MessageOriginJson = null);

    sealed record LegacyDurableEventEnvelope(
        string EventProjectorName,
        string EventType,
        string EventJson,
        DateTimeOffset EnqueuedAtUtc,
        DateTimeOffset? FailedAtUtc,
        string? ErrorMessage);

    sealed class ProjectorQueueState : IDisposable
    {
        public readonly SemaphoreSlim LifecycleGate = new(1, 1);
        public Func<IEvent, Task<EventProjectorDeliveryResult>>? ProcessMessage;
        public Func<IEvent, Task<EventProjectorDeliveryResult>>? MaxAttemptsReached;
        public int MaxReplayAttempts = DefaultMaxReplayAttempts;
        public TimeSpan ReplayInterval = DefaultReplayInterval;
        public TimeSpan PreparedReplayInterval;
        public int PreparedMaxReplayAttempts;
        public bool IsPrepared;
        public bool WorkersEnabled;
        public CancellationTokenSource? ProcessCancellation;
        public CancellationTokenSource? ReplayCancellation;
        public Task? ProcessWorker;
        public Task? ReplayWorker;

        public void DisposeWorkers()
        {
            ProcessCancellation?.Dispose();
            ReplayCancellation?.Dispose();
            ProcessCancellation = null;
            ReplayCancellation = null;
            ProcessWorker = null;
            ReplayWorker = null;
        }

        public void Dispose()
        {
            DisposeWorkers();
            LifecycleGate.Dispose();
        }
    }
}
