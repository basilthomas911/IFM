using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using System.Buffers;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Provides functionality for producing actor command and event messages using the NATS JetStream API
/// with durable, at-least-once delivery guarantees.
/// </summary>
/// <remarks>
/// This class is responsible for publishing commands and events to actor subjects using NATS JetStream.
/// Unlike <see cref="NatsActorProducer"/>, this producer uses JetStream for durable message delivery
/// and verifies acknowledgement from the server after each publish. It is designed exclusively for
/// fire-and-forget command and event messages; queries and request-reply patterns are not supported.
/// <para>
/// The producer receives a pre-configured <see cref="INatsJSContext"/> via options, allowing the caller
/// to manage the NATS connection and JetStream context lifecycle externally.
/// </para>
/// </remarks>
/// <param name="options">The NATS JetStream producer options containing the JetStream context and subject prefix.</param>
/// <param name="logger">The logger instance used to record diagnostic and lifecycle events.</param>
public class NatsJetStreamActorProducer(
    INatsJetStreamProducerOptions options,
    ILogger<NatsJetStreamActorProducer> logger,
    NatsConnectionManager? connectionManager = null,
    TimeProvider? timeProvider = null,
    IRealtimeSessionRecorder? sessionRecorder = null,
    Func<IActorSupervisor>? sessionSupervisor = null)
    : IJSActorProducer, IAsyncDisposable
{
    readonly INatsJetStreamProducerOptions _options = IsArgumentNull.Set(options);
    readonly ILogger<NatsJetStreamActorProducer> _logger = IsArgumentNull.Set(logger);
    readonly NatsConnectionManager _connectionManager = NatsRuntimeBinding.Connection(options, connectionManager);
    readonly bool _ownsConnectionManager = NatsRuntimeBinding.OwnsConnection(options, connectionManager);
    readonly TimeProvider _clock = NatsRuntimeBinding.Clock(options, timeProvider);
    int _disposeStarted;

    /// <summary>Stops owned transport activity before releasing the host lifetime gate.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
        {
            if (_disposeTask is null)
            {
                Volatile.Write(ref _disposeStarted, 1);
                _disposeTask = StopAsync().AsTask();
            }
            GC.SuppressFinalize(this);
            return new ValueTask(_disposeTask);
        }
    }

    readonly object _disposeGate = new();
    Task? _disposeTask;
    // Supervisors may stop a producer after container disposal. As with consumers,
    // retain this managed gate until collection; no WaitHandle is allocated.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2213", Justification = "Late supervisor stops must retain the managed lifecycle gate, which has no allocated WaitHandle.")]
    readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    INatsJSContext _js;
    CancellationTokenSource? _operationStopping;
    bool _isRunning;

    /// <summary>
    /// Gets a value indicating whether the NATS JetStream actor producer is currently active.
    /// </summary>
    public bool IsRunning => Volatile.Read(ref _isRunning);

    /// <summary>
    /// Starts the NATS JetStream producer for the specified mailbox.
    /// </summary>
    /// <remarks>
    /// Since the JetStream context is provided externally via options, this method simply marks
    /// the producer as running. If the producer is already started, the call is a no-op.
    /// </remarks>
    /// <param name="mailboxId">The unique identifier of the mailbox. Cannot be <see langword="null"/>.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask StartAsync(ActorMailboxId mailboxId)
        => await StartAsync(mailboxId, CancellationToken.None).ConfigureAwait(false);

    public async ValueTask StartAsync(ActorMailboxId mailboxId, CancellationToken cancellationToken)
    {
        IsArgumentNull.Check(mailboxId);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
            if (_isRunning)
                return;
            _js = await _connectionManager.GetJetStreamContextAsync(_options.Url, cancellationToken).ConfigureAwait(false);
            _operationStopping?.Dispose();
            _operationStopping = new CancellationTokenSource();
            Volatile.Write(ref _isRunning, true);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Stops the NATS JetStream producer.
    /// </summary>
    /// <remarks>
    /// Marks the producer as stopped. The external JetStream context is not disposed by this method;
    /// its lifecycle is managed by the caller.
    /// </remarks>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask StopAsync()
        => await StopAsync(CancellationToken.None).ConfigureAwait(false);

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_isRunning)
                return;
            Volatile.Write(ref _isRunning, false);
            var operationStopping = _operationStopping;
            _operationStopping = null;
            if (operationStopping is not null)
            {
                await operationStopping.CancelAsync().ConfigureAwait(false);
                operationStopping.Dispose();
            }
            if (_ownsConnectionManager)
                await _connectionManager.DisposeAsync().ConfigureAwait(false);
            _js = default!;
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write14(_logger, null, nameof(NatsJetStreamActorProducer), nameof(StopAsync));
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Sends an event to the specified actor subject using JetStream publish with acknowledgement.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event to send. Must implement <see cref="IEvent{TEntityId}"/>.</typeparam>
    /// <typeparam name="TEntityId">The type of the entity identifier. Must implement <see cref="IActorEntityId"/>.</typeparam>
    /// <param name="subject">The actor subject to which the event will be published. Cannot be <see langword="null"/>.</param>
    /// <param name="event">The event instance to send. Cannot be <see langword="null"/>.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask SendAsync<TEvent, TEntityId>(ActorSubject subject, TEvent @event)
        where TEvent : class, IEvent<TEntityId>
        where TEntityId : IActorEntityId
        => await SendAsync<TEvent, TEntityId>(subject, @event, CancellationToken.None).ConfigureAwait(false);

    public async ValueTask SendAsync<TEvent, TEntityId>(ActorSubject subject, TEvent @event, CancellationToken cancellationToken)
        where TEvent : class, IEvent<TEntityId>
        where TEntityId : IActorEntityId
    {
        ArgumentNullException.ThrowIfNull(@event);
        subject.ActorType.EnsureDeliveryType(
            ActorDeliveryType.NatsJetStream,
            nameof(NatsJetStreamActorProducer));
        if (subject.ActorType != ActorType.Event)
            throw new InvalidOperationException("JetStream actor producers accept Event subjects only.");
        try
        {
            IsArgumentNull.Check(subject);
            IsArgumentNull.Check(@event);
            await PublishAsync(subject.ToString(), @event.ToEvent<TEvent>(), cancellationToken).ConfigureAwait(false);
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write15(_logger, null, nameof(NatsJetStreamActorProducer), nameof(SendAsync), subject, @event.CommandId);
        }
        catch (Exception ex)
        {
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write16(_logger, ex, nameof(NatsJetStreamActorProducer), nameof(SendAsync), subject);
            throw;
        }
    }

    async ValueTask PublishAsync<T>(string subject, T message, CancellationToken cancellationToken)
    {
        var started = NatsMessagingMetrics.StartOperation();
        try
        {
            var operationStopping = _operationStopping
                ?? throw new InvalidOperationException("The NATS JetStream actor producer is not running.");
            using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                operationStopping.Token);
            TomasAI.IFM.Shared.EventModelActor.RealtimeActorGeneration.ThrowIfRetired();
            var origin = MessageOrigins.ForPublication(message!, _clock);
            if ((options as INatsRuntimeBinding)?.ReplayWork is { } replay)
            {
                if (sessionRecorder?.Enabled == true) throw new InvalidOperationException("REPLAY.CONFLICTING_CAPTURE_OWNER");
                using var wire = new ReplayWireBuffer();
                NatsMessagePackSerializer<T>.Default.Serialize(wire, message);
                var work = replay.PreparePublication(origin, subject.ToSubject(), wire.Sha256);
                var replayAck = await NatsWireResourceAccess.SubjectAsync(_js!,"publish",subject,__wireSubject=>_js.PublishAsync(__wireSubject, wire.WrittenMemory,
                    headers: global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Add(null, origin),
                    serializer: NatsActorProducer.SessionWireSerializer.Instance, cancellationToken: operationCancellation.Token)).ConfigureAwait(false);
                replayAck.EnsureSuccess();
                work?.ConfirmPublished();
                NatsMessagingMetrics.Published.Add(1);
                return;
            }
            if (sessionRecorder?.Enabled == true && message is IEvent source
                && source.Subject.Is(ActorType.Event, "BrokerAccountEvent", "BrokerAccountSnapshotObserved"))
            {
                if (source.Id == Guid.Empty) throw new InvalidDataException("Session account recording requires its immutable original event ID.");
                var registry = sessionSupervisor?.Invoke() ?? throw new InvalidOperationException("Session account recording requires the actual actor registry.");
                var writer = new ArrayBufferWriter<byte>();
                NatsMessagePackSerializer<T>.Default.Serialize(writer, message);
                var activity = System.Diagnostics.Activity.Current;
                var headers = global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Add(
                    global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Headers(), origin);
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(writer.WrittenSpan));
                var receipt = await sessionRecorder.RecordAsync(new RealtimeSessionArchiveRecord {
                    Kind = "AccountObservation", LogicalSourceKey = $"jetstream/v1|{subject}|{source.Id:N}|{origin?.ClockDomainId}|{origin?.RunId}",
                    Subject = subject, OriginalWire = writer.WrittenMemory, Origin = origin, EventId = source.Id,
                    Destinations = NatsActorConsumer.BuildPubSubDestinations(registry, ActorType.Event, source.Subject).ToArray(),
                    TraceParent = activity?.Id, TraceState = activity?.TraceStateString
                }, operationCancellation.Token).ConfigureAwait(false);
                if (!receipt.ArchiveOwnershipOnly || !string.Equals(receipt.OriginalWireSha256, hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Session archive did not prove original account wire ownership.");
                var recordedAck = await NatsWireResourceAccess.SubjectAsync(_js!,"publish",subject,__wireSubject=>_js.PublishAsync(__wireSubject, writer.WrittenMemory, headers: headers,
                    serializer: NatsActorProducer.SessionWireSerializer.Instance, cancellationToken: operationCancellation.Token)).ConfigureAwait(false);
                recordedAck.EnsureSuccess();
                NatsMessagingMetrics.Published.Add(1);
                return;
            }
            var acknowledgement = await NatsWireResourceAccess.SubjectAsync(_js!,"publish",subject,__wireSubject=>_js.PublishAsync(__wireSubject,
                message,
                headers: global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Add(null, origin),
                serializer: NatsMessagePackSerializer<T>.Default,
                cancellationToken: operationCancellation.Token)).ConfigureAwait(false);
            acknowledgement.EnsureSuccess();
            NatsMessagingMetrics.Published.Add(1);
        }
        catch
        {
            NatsMessagingMetrics.RecordOperationFailure(NatsMessagingMetrics.JetStreamPublishOperation);
            throw;
        }
        finally
        {
            NatsMessagingMetrics.RecordOperation(started, NatsMessagingMetrics.JetStreamPublishOperation);
        }
    }

}
