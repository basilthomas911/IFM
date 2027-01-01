using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.EventProjector;

/// <summary>
/// Claims and publishes bounded projector outbox batches. Ambiguous delivery is retried with the same event ID and
/// message identity; a lease prevents a stalled dispatcher from owning a record indefinitely.
/// </summary>
internal sealed class EventProjectorOutboxDispatcher(
    IEventSourceActorDbContext eventSource,
    EventProjectorReliabilityOptions options,
    string projectorName,
    Func<IEvent, CancellationToken, ValueTask> publishAsync,
    ILogger logger, Func<CancellationToken, Task>? processingAdmission = null,
    TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayDurableEffectTracker? replayEffects = null) : IAsyncDisposable
{
    readonly IEventSourceActorDbContext _eventSource = eventSource ?? throw new ArgumentNullException(nameof(eventSource));
    readonly EventProjectorReliabilityOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
    readonly string _projectorName = RequireName(projectorName);
    readonly Func<IEvent, CancellationToken, ValueTask> _publishAsync = publishAsync ?? throw new ArgumentNullException(nameof(publishAsync));
    readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    readonly SemaphoreSlim _signal = new(0, 1);
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "StopAsync exchanges ownership into a local and disposes it in finally; DisposeAsync also releases any residual field.")]
    CancellationTokenSource? _stopping;
    Task? _worker;
    readonly IReplayIndependentRunSource? independentRuns = replayEffects as IReplayIndependentRunSource;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_worker is { IsCompleted: false })
            return Task.CompletedTask;
        _stopping?.Dispose();
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (independentRuns is null) _worker = RunAsync(_stopping.Token);
        else
        {
            // The shared dispatcher belongs to the application, not whichever Run
            // happened to start its actor. Every batch enters a captured owner below.
            var token = _stopping.Token;
            if (ExecutionContext.IsFlowSuppressed()) _worker = Task.Run(() => RunAsync(token));
            else { using var suppressed = ExecutionContext.SuppressFlow(); _worker = Task.Run(() => RunAsync(token)); }
        }
        Signal();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var stopping = Interlocked.Exchange(ref _stopping, null);
        var worker = Interlocked.Exchange(ref _worker, null);
        if (stopping is null)
            return;
        await stopping.CancelAsync().ConfigureAwait(false);
        try
        {
            if (worker is not null) await worker.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Expected worker cancellation during host shutdown.
        }
        finally
        {
            stopping.Dispose();
        }
    }

    public void Signal()
    {
        try
        {
            if (_signal.CurrentCount == 0)
                _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // An existing signal already schedules the dispatch.
        }
        catch (ObjectDisposedException)
        {
            // Host shutdown already removed the dispatcher.
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async Task RunAsync(CancellationToken cancellationToken)
    {
        if (processingAdmission is not null)
            await processingAdmission(cancellationToken).ConfigureAwait(false);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // Dispatch is driven by the in-process staging signal. The timeout is only a safety net for
                // missed signals, retry timestamps becoming due, and rows staged by another process.
                await _signal.WaitAsync(_options.OutboxPollingInterval, cancellationToken).ConfigureAwait(false);
                while (await DispatchBatchAsync(cancellationToken).ConfigureAwait(false) == _options.OutboxBatchSize)
                {
                    // Continue draining complete batches until this pass reaches the current tail.
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Normal shutdown.
                break;
            }
            catch (Exception ex)
            {
                global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write1(_logger, ex, nameof(EventProjectorOutboxDispatcher), nameof(RunAsync), _projectorName);
                await Task.Delay(_options.OutboxPollingInterval, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal async Task<int> DispatchBatchAsync(CancellationToken cancellationToken = default)
    {
        if (independentRuns is null) return await DispatchOwnedBatchAsync(cancellationToken).ConfigureAwait(false);
        var leases = independentRuns.CaptureIndependentRuns("projector-outbox/" + _projectorName);
        var maximumBatch = 0;
        try
        {
            foreach (var lease in leases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var context = lease.Enter();
                    maximumBatch = Math.Max(maximumBatch, await DispatchOwnedBatchAsync(cancellationToken).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    // A failed private database must not starve other registered owners.
                    PersistenceDiagnosticLog.Write1(_logger, error, nameof(EventProjectorOutboxDispatcher), nameof(DispatchBatchAsync), _projectorName);
                }
            }
        }
        finally { foreach (var lease in leases) lease.Dispose(); }
        return maximumBatch;
    }

    async Task<int> DispatchOwnedBatchAsync(CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var dispatchToken = Guid.NewGuid();
        var messages = await _eventSource.ClaimEventProjectorOutboxAsync(
            _projectorName,
            dispatchToken,
            nowUtc,
            _options.OutboxDispatchLeaseDuration,
            _options.OutboxBatchSize,
            cancellationToken).ConfigureAwait(false);
        foreach (var message in messages)
            await DispatchAsync(message, cancellationToken).ConfigureAwait(false);
        return messages.Count;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    async Task DispatchAsync(EventProjectorOutboxReadModel message, CancellationToken cancellationToken)
    {
        var startedTimestamp = EventProjectorMetrics.GetOutboxTimestamp();
        EventProjectorMetrics.WorkerBusy(_projectorName);
        try
        {
            var staged = replayEffects?.ClaimCommittedEffect(message.Origin, "projector-outbox/" + message.MessageId,
                EventProjectorOutboxSerializer.ReplayPayloadHash(message.EventTypeName, message.EventPayload));
            using var replayContext = staged?.EnterDispatchContext();
            var domainEvent = TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Restore(
                EventProjectorOutboxSerializer.Deserialize(message.EventTypeName, message.EventPayload), message.Origin);
            await _publishAsync(domainEvent, cancellationToken).ConfigureAwait(false);
            var publishedAtUtc = DateTime.UtcNow;
            if (!await _eventSource.MarkEventProjectorOutboxPublishedAsync(
                    message,
                    publishedAtUtc,
                    cancellationToken).ConfigureAwait(false))
            {
                global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write2(_logger, null, nameof(EventProjectorOutboxDispatcher), nameof(DispatchAsync), message.MessageId);
                EventProjectorMetrics.RecordOutboxPublish(_projectorName, "marker-conflict", startedTimestamp);
            }
            else
            {
                staged?.ConfirmDispatched();
                EventProjectorMetrics.RecordOutboxPublish(_projectorName, "published", startedTimestamp);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var nowUtc = DateTime.UtcNow;
            var terminal = IsPermanent(ex)
                || message.AttemptCount >= _options.MaximumOutboxAttempts;
            DateTime? nextAttemptAtUtc = terminal ? null : nowUtc.Add(GetRetryDelay(message.AttemptCount));
            _ = await _eventSource.ReleaseEventProjectorOutboxAsync(
                message,
                terminal ? EventProjectorOutboxStatus.Failed : EventProjectorOutboxStatus.Retrying,
                nextAttemptAtUtc,
                ex.ToString(),
                nowUtc,
                CancellationToken.None).ConfigureAwait(false);
            global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write3(_logger, ex, nameof(EventProjectorOutboxDispatcher), nameof(DispatchAsync), message.MessageId, message.AttemptCount, terminal);
            EventProjectorMetrics.RecordOutboxPublish(
                _projectorName, terminal ? "terminal-failed" : "retried", startedTimestamp);
        }
        finally
        {
            EventProjectorMetrics.WorkerAvailable(_projectorName);
        }
    }

    TimeSpan GetRetryDelay(int attemptCount)
    {
        var exponent = Math.Clamp(attemptCount - 1, 0, 6);
        var ticks = _options.InitialReplayDelay.Ticks * (1L << exponent);
        return TimeSpan.FromTicks(Math.Min(ticks, TimeSpan.FromMinutes(2).Ticks));
    }

    static bool IsPermanent(Exception exception) => exception is
        TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException;

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _stopping?.Dispose();
        _stopping = null;
        _signal.Dispose();
    }

    static string RequireName(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value;
    }
}
