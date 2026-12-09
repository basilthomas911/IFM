using System.Diagnostics;
using TomasAI.IFM.Shared.EventModelActor;
using Microsoft.Extensions.Logging;
using System.Threading.Channels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.EventProjector;

/// <summary>
/// Projector-scoped, process-local queue for descriptors that explicitly opt out of durable replay.
/// </summary>
internal sealed class EventProjectorTransientQueue(
    string projectorName,
    int capacity,
    ILogger logger, IReplayDeferredWorkTracker? replayWork = null,
    TimeProvider? businessClock = null) : IEventProjectorTransientQueue, IAsyncDisposable
{
    readonly string _projectorName = string.IsNullOrWhiteSpace(projectorName)
        ? throw new ArgumentException("The projector name is required.", nameof(projectorName))
        : projectorName;
    readonly int _capacity = capacity > 0
        ? capacity
        : throw new ArgumentOutOfRangeException(nameof(capacity));
    readonly ILogger _logger = logger
        ?? throw new ArgumentNullException(nameof(logger));
    readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    readonly record struct Pending(IEvent Event, ActivityContext Context, IReplayDeferredWork? Work);
    Channel<Pending>? _channel;
    CancellationTokenSource? _workerCancellation;
    Task? _worker;

    public async ValueTask StartAsync(
        Func<IEvent, CancellationToken, ValueTask> handler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(handler);
        cancellationToken.ThrowIfCancellationRequested();
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_worker is { IsCompleted: false })
                return;

            _workerCancellation?.Dispose();
            _workerCancellation = new CancellationTokenSource();
            _channel = Channel.CreateBounded<Pending>(new BoundedChannelOptions(_capacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false
            });
            _worker = RunAsync(_channel.Reader, handler, _workerCancellation.Token);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async ValueTask EnqueueAsync(
        IEvent domainEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var channel = Volatile.Read(ref _channel)
            ?? throw new InvalidOperationException(
                $"The non-durable queue for projector '{_projectorName}' has not been started.");
        var pending = Prepare(domainEvent);
        var admitted = false;
        try
        {
            await channel.Writer.WriteAsync(pending, cancellationToken).ConfigureAwait(false);
            admitted = true; pending.Work?.ConfirmAdmitted();
        }
        catch (ChannelClosedException ex)
        {
            throw new InvalidOperationException(
                $"The non-durable queue for projector '{_projectorName}' is not accepting events.", ex);
        }
        finally { if (!admitted) pending.Work?.RejectBeforeAdmission(); }
    }

    /// <inheritdoc />
    public bool TryEnqueueSnapshot(IEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var channel = Volatile.Read(ref _channel);
        if (channel is null) return false;
        var pending = Prepare(domainEvent);
        if (channel.Writer.TryWrite(pending)) { pending.Work?.ConfirmAdmitted(); return true; }
        pending.Work?.RejectBeforeAdmission(); return false;
    }

    Pending Prepare(IEvent value)
    {
        var origin = replayWork is null ? null : MessageOrigins.ForPublication(value, businessClock ?? TimeProvider.System);
        return new(value, Activity.Current?.Context ?? default, replayWork?.RegisterDeferredWork(origin, "transient-projector/" + _projectorName));
    }

    public async ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var channel = _channel;
            var worker = _worker;
            if (channel is null || worker is null)
                return;

            channel.Writer.TryComplete();
            try
            {
                await worker.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (_workerCancellation is { } cancelWorker) await cancelWorker.CancelAsync().ConfigureAwait(false);
                var abandoned = channel.Reader.CanCount ? channel.Reader.Count : 0;
                EventProjectorMetrics.RecordEvent(_projectorName, "abandoned-on-shutdown", "transient");
                global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write5(_logger, null, nameof(EventProjectorTransientQueue), nameof(StopAsync), abandoned, _projectorName);
                throw;
            }

            _channel = null;
            _worker = null;
            _workerCancellation.Dispose();
            _workerCancellation = null;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Projector boundary records an isolated projection failure or cleanup error; failures must not silently stop unrelated projection processing.")]
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _workerCancellation?.Dispose();
        _lifecycleGate.Dispose();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Transient snapshot failures are logged and dropped while the queue continues processing new snapshots.")]
    async Task RunAsync(
        ChannelReader<Pending> reader,
        Func<IEvent, CancellationToken, ValueTask> handler,
        CancellationToken cancellationToken)
    {
        // Do not attach later untraced events to the command that started this worker.
        Activity.Current = null;
        try
        {
            await foreach (var pending in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var domainEvent = pending.Event;
                using var trace = pending.Context != default
                    ? ActorTrace.Source.StartActivity("projector.process", ActivityKind.Internal, pending.Context) : null;
                try
                {
                    using (pending.Work?.EnterProcessingContext())
                        await handler(domainEvent, cancellationToken).ConfigureAwait(false);
                    pending.Work?.ConfirmCompleted();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    EventProjectorMetrics.RecordEvent(_projectorName, "worker-failed", "transient");
                    global::TomasAI.IFM.Application.EventProjector.PersistenceDiagnosticLog.Write6(_logger, ex, nameof(EventProjectorTransientQueue), nameof(RunAsync), domainEvent.EventId, _projectorName);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal transient worker cancellation.
        }
    }
}
