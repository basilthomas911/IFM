using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Net;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Extensions;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Represents a NATS JetStream consumer that subscribes to and processes actor event messages
/// with durable, at-least-once delivery guarantees.
/// </summary>
/// <remarks>
/// This class manages the lifecycle of a NATS JetStream consumer that subscribes to event messages
/// for a given <see cref="ActorType.Event"/>. Incoming messages are deserialized and dispatched to the
/// appropriate actor's mailbox for processing. Unlike <see cref="NatsActorConsumer"/>, this consumer
/// uses JetStream for durable message delivery and acknowledges each message after successful processing.
/// It is designed exclusively for actor event messages (publish-subscribe pattern).
/// It can be started and stopped asynchronously, and its running state can be queried via the
/// <see cref="IsRunning"/> property.
/// </remarks>
/// <param name="options">The NATS JetStream consumer options containing connection and stream configuration.</param>
/// <param name="logger">The logger instance used to record diagnostic and lifecycle events.</param>
public class NatsJetStreamActorConsumer(
    INatsJetStreamConsumerOptions options,
    ILogger logger,
    NatsConnectionManager? connectionManager = null,
    ActorAdmissionOptions? admissionOptions = null)
    : IJSActorConsumer, IAsyncDisposable
{
    readonly INatsJetStreamConsumerOptions _options = IsArgumentNull.Set(options);
    readonly INatsSerializer<byte[]> _deserializer = new NatsByteArrayMessageSerializer();
    readonly ILogger _logger = IsArgumentNull.Set(logger);
    readonly string _serviceId = "NatsJetStreamActorConsumer";
    readonly NatsConnectionManager _connectionManager = NatsRuntimeBinding.Connection(options, connectionManager);
    readonly bool _ownsConnectionManager = NatsRuntimeBinding.OwnsConnection(options, connectionManager);
    readonly TimeSpan _negativeAcknowledgeDelay = TimeSpan.FromMilliseconds(
        Math.Max(0, admissionOptions?.JetStreamNakDelayMilliseconds ?? 250));
    int _disposeStarted;

    readonly object _disposeGate = new();
    Task? _disposeTask;

    /// <summary>Joins transport shutdown; concurrent disposal and late supervisor stops remain idempotent.</summary>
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
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA2213",Justification="Lifecycle waiters may still observe this managed semaphore after disposal begins; it has no allocated WaitHandle and is reclaimed with the consumer.")]

    // StopAsync can still be called by the supervisor after container disposal begins.
    // Keep this managed gate usable until the consumer is collected; no wait handle is created.
    readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    IActorSupervisor _supervisor = default!;
    ActorType _actorType;

    NatsClient? _nc;
    NatsJSConsumeOpts _consumerOpts;
    CancellationTokenSource _cts = new();
    Task? _loopTask;
    bool _isRunning;

    internal string StreamName { get; private set; } = string.Empty;
    internal string ConsumerName { get; private set; } = string.Empty;

    // striped dispatch channels for concurrent mailbox delivery with deferred ACK
    Channel<(NatsMsg<byte[]> Msg, ActorSubject Subject, INatsJSMsg<byte[]>? JsMsg, bool IsRoutedMessage)>[]? _stripeChannels;
    Channel<(NatsOwnedEventMessage Msg, ActorSubject Subject, EventFanoutDelivery Delivery)>[]?
        _ownedStripeChannels;
    Task[]? _dispatcherTasks;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "The parameter name is part of the existing published actor API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserve the existing published actor implementation signature.")]
    public async ValueTask StartAsync(IActorSupervisor supervisor, ActorType actorType, string consumerName = default!)
        => await StartAsync(supervisor, actorType, consumerName, CancellationToken.None).ConfigureAwait(false);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "The parameter name is part of the existing published actor API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserve the existing published actor implementation signature.")]
    public async ValueTask StartAsync(
        IActorSupervisor supervisor,
        ActorType actorType,
        string consumerName,
        CancellationToken cancellationToken)
    {
        actorType.EnsureDeliveryType(
            ActorDeliveryType.NatsJetStream,
            nameof(NatsJetStreamActorConsumer));
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
            await StartCoreAsync(supervisor, actorType, consumerName, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Starts the NATS JetStream consumer for the specified actor type and begins processing
    /// actor event messages routed through the given supervisor.
    /// </summary>
    /// <remarks>
    /// Initializes the NATS client connection, creates or updates the JetStream stream for the
    /// actor type, creates a durable consumer, and starts a background message loop.
    /// If the consumer is already started, the call is a no-op.
    /// <para>
    /// This consumer is designed exclusively for event actor types. All incoming messages are
    /// deserialized and posted to the matching actor's mailbox located via
    /// <see cref="IActorSupervisor.Children"/>. Each message is acknowledged after successful processing.
    /// The background loop runs until <see cref="StopAsync"/> is called.
    /// </para>
    /// </remarks>
    /// <param name="supervisor">The actor supervisor whose children contain the target actor mailboxes.</param>
    /// <param name="actorType">The actor type that determines the JetStream stream and subject pattern.</param>
    /// <returns>A <see cref="ValueTask"/> that completes once the consumer has been started.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a received message targets an actor identifier that
    /// does not exist in the supervisor's <see cref="IActorSupervisor.Children"/> collection.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    async ValueTask StartCoreAsync(
        IActorSupervisor supervisor,
        ActorType actorType,
        string consumerName,
        CancellationToken cancellationToken)
    {
        try
        {
            ActorExtensions.DataSerializer ??= new NatsMessagePackDataSerializer();
            global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorExtensions.MsgSerializer ??= new NatsByteArrayMessageSerializer();
            _supervisor = IsArgumentNull.Set(supervisor);
            _actorType = actorType;
            if (_nc is not null)
            {
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write39(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(StartCoreAsync), _actorType);
                return;
            }

            _nc = await _connectionManager.GetClientAsync(_options.Url, cancellationToken).ConfigureAwait(false);
            var js = await _connectionManager.GetJetStreamContextAsync(_options.Url, cancellationToken).ConfigureAwait(false);
            var normalNames=NormalNatsCompiledResourceNames.ActorFanout(_actorType,consumerName,_options.StreamName,_options.DurableConsumerName,_options.FilterSubject);
            var streamName=normalNames.Stream;var durableName=normalNames.Consumer;
            var streamSubject=normalNames.Subject;var consumerSubjectFilter=normalNames.Filter;

            // JetStream permits only one stream to own a subject namespace. Reuse the stream
            // already covering Event.> so actor consumers and durable UI listeners can each
            // create their own durable consumer without duplicating the published message.
            var stream = await ResolveStreamAsync(
                js,
                streamName,
                streamSubject,
                cancellationToken).ConfigureAwait(false);
            streamName = stream.Info.Config.Name;

            var consumerConfig = new ConsumerConfig(durableName)
            {
                FilterSubject = consumerSubjectFilter,
                AckPolicy = ConsumerConfigAckPolicy.Explicit,
                DeliverPolicy = ConsumerConfigDeliverPolicy.All,
                MaxAckPending = GetOutstandingLimit()
            };

            // A JetStream stream can be rebuilt after storage corruption while its durable
            // consumer metadata survives. In that case the acknowledgement floor can point
            // beyond the rebuilt stream and JetStream silently treats retained messages as
            // already delivered. Startup purging can leave the rebuilt stream empty, so
            // validate its cursor even before the first new lifecycle event is published.
            // Valid acknowledgement floors, including those on purged streams, are retained.
            var consumer = await (NatsWireResourceAccess.ConsumerAsync(js!,streamName,consumerConfig,(__wireStream,__wireConfig)=>js.CreateOrUpdateConsumerAsync(__wireStream,__wireConfig, cancellationToken))).ConfigureAwait(false);
            var currentStream = await NatsWireResourceAccess.StreamLookupAsync(js!,"stream-read",streamName,__wireStream=>js.GetStreamAsync(__wireStream,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (RequiresCursorRecovery(
                    Convert.ToUInt64(currentStream.Info.State.LastSeq),
                    Convert.ToUInt64(consumer.Info.AckFloor.StreamSeq)))
            {
                NatsJetStreamActorConsumerLogging.RecoveringInvalidDurableCursor(
                    _logger,
                    streamName,
                    durableName,
                    Convert.ToUInt64(currentStream.Info.State.Messages),
                    Convert.ToUInt64(currentStream.Info.State.FirstSeq),
                    Convert.ToUInt64(currentStream.Info.State.LastSeq),
                    Convert.ToUInt64(consumer.Info.AckFloor.StreamSeq));
                await NatsWireResourceAccess.ConsumerLookupAsync(js!,"consumer-write",streamName,durableName,(__wireStream,__wireConsumer)=>js.DeleteConsumerAsync(__wireStream,__wireConsumer, cancellationToken))
                    .ConfigureAwait(false);
                consumer = await NatsWireResourceAccess.ConsumerAsync(js!,streamName,consumerConfig,(__wireStream,__wireConfig)=>js.CreateOrUpdateConsumerAsync(__wireStream,__wireConfig,
                    cancellationToken)).ConfigureAwait(false);
            }
            StreamName = streamName;
            ConsumerName = durableName;

            _consumerOpts = new()
            {
                MaxMsgs = GetMaxMessages(),
                ThresholdMsgs = GetThresholdMessages(),
                DrainOnCancel = true
            };

            _cts.Dispose();
            _cts = new CancellationTokenSource();
            var ctsRequestToken = _cts.Token;

            // create striped dispatch channels and start dispatcher tasks
            var dispatcherCount = Math.Max(1, _options.DispatcherCount);
            _dispatcherTasks = new Task[dispatcherCount];
            if (_options.UseOwnedEventPayloads)
            {
                _ownedStripeChannels =
                    new Channel<(NatsOwnedEventMessage, ActorSubject, EventFanoutDelivery)>[dispatcherCount];
                for (var i = 0; i < dispatcherCount; i++)
                {
                    _ownedStripeChannels[i] = Channel.CreateBounded<(
                        NatsOwnedEventMessage,
                        ActorSubject,
                        EventFanoutDelivery)>(new BoundedChannelOptions(GetDispatcherCapacity())
                        {
                            SingleWriter = true,
                            SingleReader = true,
                            FullMode = BoundedChannelFullMode.Wait
                        });
                    _dispatcherTasks[i] = OwnedDispatchLoopAsync(
                        _ownedStripeChannels[i].Reader);
                }
            }
            else
            {
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write40(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(StartCoreAsync));
                _stripeChannels =
                    new Channel<(NatsMsg<byte[]>, ActorSubject, INatsJSMsg<byte[]>?, bool)>[dispatcherCount];
                for (var i = 0; i < dispatcherCount; i++)
                {
                    _stripeChannels[i] = Channel.CreateBounded<(
                        NatsMsg<byte[]>,
                        ActorSubject,
                        INatsJSMsg<byte[]>?,
                        bool)>(new BoundedChannelOptions(GetDispatcherCapacity())
                        {
                            // Routed legacy messages can be written by every dispatcher.
                            SingleWriter = false,
                            SingleReader = true,
                            FullMode = BoundedChannelFullMode.Wait
                        });
                    _dispatcherTasks[i] = DispatchLoopAsync(_stripeChannels[i].Reader);
                }
            }

            _isRunning = true;
            _loopTask = RunMessageLoopAsync(consumer, ctsRequestToken);
            _logger.LogInformationEvent(_serviceId,"{Component}.{Method} "+"NATS JetStream {ActorType} consumer started with {DispatcherCount} dispatch stripes.",nameof(NatsJetStreamActorConsumer),nameof(StartCoreAsync),_actorType,dispatcherCount);
        }
        catch (Exception ex)
        {
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write41(_logger, ex, nameof(NatsJetStreamActorConsumer), nameof(StartCoreAsync), _actorType);
            throw;
        }
    }

    /// <summary>
    /// Stops the NATS JetStream actor event consumer and releases all associated resources.
    /// </summary>
    /// <remarks>
    /// Cancels the active message loop, disposes the NATS client, and sets <see cref="IsRunning"/> to
    /// <see langword="false"/>. No further actor event messages will be consumed after this method
    /// completes. If the consumer has not been started, the call is a no-op and a debug message is logged.
    /// </remarks>
    /// <returns>A <see cref="ValueTask"/> that completes once the consumer has been stopped and disposed.</returns>
    public async ValueTask StopAsync()
        => await StopAsync(CancellationToken.None).ConfigureAwait(false);

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>Only an authenticated failed pretrade owner may release the shared manager after its durable no-obligation proof.</summary>
    public bool OwnedFailureConnectionReleased { get; private set; }
    public async ValueTask StopAfterOwnedFailureAsync(CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { cancellationToken.ThrowIfCancellationRequested(); await StopCoreAsync(true).ConfigureAwait(false); }
        finally { _lifecycleGate.Release(); }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S1751", Justification = "This bounded async enumeration intentionally selects only the first stream matching the exact subject filter, then disposes the enumerator.")]
    static async ValueTask<INatsJSStream> ResolveStreamAsync(
        INatsJSContext jetStream,
        string configuredStreamName,
        string streamSubject,
        CancellationToken cancellationToken)
    {
        await foreach (var stream in jetStream.ListStreamsAsync(
            streamSubject,
            cancellationToken).ConfigureAwait(false))
        {
            var configuration = stream.Info.Config;
            return JetStreamTransportRetention.EnsureFanOut(configuration)
                ? await jetStream.UpdateStreamAsync(configuration, cancellationToken).ConfigureAwait(false)
                : stream;
        }

        INatsJSStream? configuredStream = null;
        await foreach (var stream in jetStream.ListStreamsAsync(
            cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(stream.Info.Config.Name, configuredStreamName, StringComparison.Ordinal))
            {
                configuredStream = stream;
                break;
            }
        }

        if (configuredStream is null)
        {
            return await jetStream.CreateStreamAsync(
                JetStreamTransportRetention.CreateFanOut(configuredStreamName, streamSubject),
                cancellationToken).ConfigureAwait(false);
        }

        var config = configuredStream.Info.Config;
        var subjects = config.Subjects ?? [];
        var changed = JetStreamTransportRetention.EnsureFanOut(config);
        if (!subjects.Contains(streamSubject, StringComparer.Ordinal))
        {
            config.Subjects = [.. subjects, streamSubject];
            changed = true;
        }
        if (changed)
            configuredStream = await jetStream.UpdateStreamAsync(config, cancellationToken)
                .ConfigureAwait(false);

        return configuredStream;
    }

    /// <summary>
    /// Determines whether a durable consumer cursor is impossible for the retained stream state
    /// and must be recreated so retained messages can be delivered.
    /// </summary>
    /// <param name="lastStreamSequence">The stream's current last sequence.</param>
    /// <param name="acknowledgementFloorStreamSequence">The durable consumer's acknowledged stream sequence.</param>
    /// <returns>
    /// <see langword="true"/> when the durable acknowledgement floor is strictly beyond the
    /// stream's last sequence, even if startup purging has removed every message.
    /// </returns>
    internal static bool RequiresCursorRecovery(
        ulong lastStreamSequence,
        ulong acknowledgementFloorStreamSequence)
        => acknowledgementFloorStreamSequence > lastStreamSequence;

    int GetDispatcherCapacity()
        => _options switch
        {
            NatsJetStreamConsumerOptions concrete => concrete.DispatcherCapacity,
            { DispatcherCapacity: > 0 } => _options.DispatcherCapacity,
            _ => NatsJetStreamConsumerOptions.ExistingDispatcherCapacity
        };

    int GetOutstandingLimit()
        => _options switch
        {
            NatsJetStreamConsumerOptions concrete => concrete.GetOutstandingLimit(),
            { MaxAckPending: > 0 } => _options.MaxAckPending,
            _ => checked(GetDispatcherCapacity() * Math.Max(1, _options.DispatcherCount))
        };

    int GetMaxMessages()
        => _options switch
        {
            NatsJetStreamConsumerOptions concrete => concrete.GetMaxMessages(),
            { MaxMessages: > 0 } => _options.MaxMessages,
            _ => GetOutstandingLimit()
        };

    int GetThresholdMessages()
        => _options switch
        {
            NatsJetStreamConsumerOptions concrete => concrete.GetThresholdMessages(),
            { ThresholdMessages: > 0 } => _options.ThresholdMessages,
            _ => GetDispatcherCapacity()
        };

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    async ValueTask StopCoreAsync(bool originalFailedOwner = false)
    {
        Exception? completedFailure = null;
        try
        {
            if (_nc is null)
            {
                if (originalFailedOwner) { await _connectionManager.DisposeAsync().ConfigureAwait(false); OwnedFailureConnectionReleased = true; }
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write42(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(StopCoreAsync), _actorType);
                return;
            }

            await _cts.CancelAsync().ConfigureAwait(false);

            // Await the background loop so it observes cancellation before we dispose
            // the NATS client it is reading from, preventing use-after-dispose.
            if (_loopTask is not null)
            {
                try { await _loopTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { /* expected */ }
                catch (ObjectDisposedException)
                {
                    // A shared connection can be disposed by the host immediately before
                    // the supervisor reaches this consumer. The loop may therefore have
                    // recorded a transport-disposal fault before its token was canceled.
                    // Once StopAsync has requested cancellation, that completed fault is
                    // an expected, idempotent shutdown outcome.
                }
                catch (Exception ex) when (originalFailedOwner && _loopTask.IsCompleted) { completedFailure = ex; }
            }
            _loopTask = null;

            // Complete all stripe writers so dispatchers drain remaining items and exit.
            if (_stripeChannels is not null)
            {
                foreach (var ch in _stripeChannels)
                    ch.Writer.TryComplete();
            }
            if (_ownedStripeChannels is not null)
            {
                foreach (var ch in _ownedStripeChannels)
                    ch.Writer.TryComplete();
            }

            // Await all dispatcher tasks.
            if (_dispatcherTasks is not null)
            {
                try { await Task.WhenAll(_dispatcherTasks).ConfigureAwait(false); }
                catch (OperationCanceledException) { /* expected */ }
                catch (Exception ex) when (originalFailedOwner && _dispatcherTasks.All(t => t.IsCompleted))
                { completedFailure = completedFailure is null ? ex : new AggregateException(completedFailure, ex); }
            }
            _stripeChannels = null;
            _ownedStripeChannels = null;
            _dispatcherTasks = null;

            _cts.Dispose();
            if (_ownsConnectionManager || originalFailedOwner)
                await _connectionManager.DisposeAsync().ConfigureAwait(false);
            if (originalFailedOwner) OwnedFailureConnectionReleased = true;
            _nc = null;
            _isRunning = false;
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write43(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(StopCoreAsync), _actorType);
            if (completedFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(completedFailure).Throw();
        }
        catch (Exception ex)
        {
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write44(_logger, ex, nameof(NatsJetStreamActorConsumer), nameof(StopCoreAsync), _actorType);
            throw;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the NATS JetStream actor event consumer loop is currently running.
    /// </summary>
    /// <value><see langword="true"/> if the consumer is actively processing actor event messages; otherwise, <see langword="false"/>.</value>
    public bool IsRunning => _isRunning;

    /// <summary>
    /// Runs the JetStream message loop for actor event messages. Continuously consumes messages
    /// from the JetStream durable consumer and dispatches them to the corresponding actor mailboxes.
    /// Each message is acknowledged after successful processing.
    /// </summary>
    /// <param name="consumer">The JetStream consumer to consume messages from.</param>
    /// <param name="ctsRequestToken">The cancellation token used to signal the loop to stop.</param>
    /// <returns>A <see cref="ValueTask"/> that completes when the loop exits.</returns>
    async Task RunMessageLoopAsync(INatsJSConsumer consumer, CancellationToken cancellationToken)
    {
        try
        {
            if (_options.UseOwnedEventPayloads)
                await OwnedJetStreamMessageLoopAsync(consumer, cancellationToken).ConfigureAwait(false);
            else
                await JetStreamMessageLoopAsync(consumer, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // NATS.Net drains buffered JetStream messages before completing cancellation.
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            // Host disposal can release the shared connection immediately after the
            // consumer token is canceled. That race is an expected shutdown outcome.
        }
        finally
        {
            _isRunning = false;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask JetStreamMessageLoopAsync(INatsJSConsumer consumer, CancellationToken ctsRequestToken)
    {
        if ((options as INatsRuntimeBinding)?.ReplayWork is not null)
            throw new InvalidOperationException("REPLAY.OWNED_EVENT_DELIVERY_REQUIRED");
        var stripes = _stripeChannels!;
        var stripeCount = stripes.Length;
        _logger.LogInformationEvent(_serviceId,"{Component}.{Method} "+"JetStream {ActorType} consumer started",nameof(NatsJetStreamActorConsumer),nameof(JetStreamMessageLoopAsync),_actorType);
        while (!ctsRequestToken.IsCancellationRequested)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write46(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(JetStreamMessageLoopAsync), _actorType);
            var messagesRead = 0;
            await foreach (var msg in NatsAccessRoute.Enumerate(consumer!,()=>consumer.ConsumeAsync(opts: _consumerOpts, serializer: _deserializer, cancellationToken: ctsRequestToken)).ConfigureAwait(false))
            {
                try
                {
                    if (msg.Data is null)
                    {
                        await NatsWireResourceAccess.MessageAsync(msg!,"ack",()=>msg.AckAsync(cancellationToken: ctsRequestToken)).ConfigureAwait(false);
                        continue;
                    }
                    messagesRead++;
                    NatsMessagingMetrics.Received.Add(1);
                    NatsMessagingMetrics.RecordLegacyPayloadCopy(msg.Data.Length);
                    if (msg.Metadata?.NumDelivered > 1)
                        NatsMessagingMetrics.RecordJetStreamRedelivery(_actorType);
                    if (_logger.IsEnabled(LogLevel.Debug))
                        NatsAdditionalDiagnosticLog.Received(_logger,nameof(NatsJetStreamActorConsumer),nameof(JetStreamMessageLoopAsync),_actorType,msg.Subject);

                    // parse subject and route to a dispatch stripe by entity hash.
                    // Same entity always maps to the same stripe, preserving per-entity FIFO ordering.
                    if (!TryParseActorSubject(msg.Subject, out var msgSubject))
                    {
                        await TerminateMalformedSubjectAsync(msg, msg.Subject).ConfigureAwait(false);
                        continue;
                    }
                    var primaryExists = _supervisor.ActorExists(msgSubject.ActorId);
                    var routes = _supervisor.GetEventRoutes(msgSubject.ActorTypeId);
                    if (!primaryExists && routes.IsEmpty)
                    {
                        NatsMessagingMetrics.ListenerOnlyEvents.Add(1);
                        await NatsWireResourceAccess.MessageAsync(msg!,"ack",()=>msg.AckAsync(cancellationToken: CancellationToken.None))
                            .ConfigureAwait(false);
                        continue;
                    }
                    var natsMsg = new NatsMsg<byte[]>(msg.Subject, msg.ReplyTo, default, default, msg.Data, msg.Connection, default);
                    if (!primaryExists)
                    {
                        foreach (var route in routes)
                        {
                            var routedSubject = new ActorSubject(
                                route.ActorType,
                                route.Name,
                                msgSubject.Verb,
                                msgSubject.EntityId);
                            var routedStripe = (routedSubject.ThreadId.GetHashCode() & 0x7FFF_FFFF) % stripeCount;
                            await stripes[routedStripe].Writer.WriteAsync(
                                (natsMsg, routedSubject, null, true),
                                ctsRequestToken).ConfigureAwait(false);
                        }
                        await NatsWireResourceAccess.MessageAsync(msg!,"ack",()=>msg.AckAsync(cancellationToken: CancellationToken.None))
                            .ConfigureAwait(false);
                        continue;
                    }
                    var stripe = (msgSubject.ThreadId.GetHashCode() & 0x7FFF_FFFF) % stripeCount;
                    await (stripes[stripe].Writer.WriteAsync((natsMsg, msgSubject, msg, false), ctsRequestToken)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"NATS JetStream consumer failed to process message for {Subject}.",nameof(NatsJetStreamActorConsumer),nameof(JetStreamMessageLoopAsync),msg.Subject);
                }
            }
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write47(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(JetStreamMessageLoopAsync), _actorType, messagesRead);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "Pooled payload ownership is explicitly transferred on successful admission; the existing finally/catch disposes untransferred messages and their source owner. Disposing admitted messages here would invalidate worker-owned memory.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask OwnedJetStreamMessageLoopAsync(
        INatsJSConsumer consumer,
        CancellationToken cancellationToken)
    {
        var stripes = _ownedStripeChannels!;
        var stripeCount = stripes.Length;
        _logger.LogInformationEvent(
            _serviceId,            "{Component}.{Method} "+"JetStream {ActorType} consumer started with shared owned event payloads",nameof(NatsJetStreamActorConsumer),nameof(OwnedJetStreamMessageLoopAsync),            _actorType);

        while (!cancellationToken.IsCancellationRequested)
        {
            var messagesRead = 0;
            await foreach (var msg in NatsAccessRoute.Enumerate(consumer!,()=>consumer.ConsumeAsync(
                opts: _consumerOpts,
                serializer: NatsDefaultSerializer<NatsMemoryOwner<byte>>.Default,
                cancellationToken: cancellationToken)).ConfigureAwait(false))
            {
                NatsSharedEventPayload? payload = null;
                var ownerTransferred = false;
                try
                {
                    msg.EnsureSuccess();
                    if (msg.Data.Memory.IsEmpty)
                    {
                        await NatsWireResourceAccess.MessageAsync(msg!,"ack",()=>msg.AckAsync(cancellationToken: CancellationToken.None))
                            .ConfigureAwait(false);
                        continue;
                    }

                    payload = new NatsSharedEventPayload(msg.Data, global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Extract(msg.Headers), headers: msg.Headers);
                    ownerTransferred = true;
                    messagesRead++;
                    NatsMessagingMetrics.Received.Add(1);
                    if (msg.Metadata?.NumDelivered > 1)
                        NatsMessagingMetrics.RecordJetStreamRedelivery(_actorType);

                    if (!TryParseActorSubject(msg.Subject, out var sourceSubject))
                    {
                        await TerminateMalformedSubjectAsync(msg, msg.Subject).ConfigureAwait(false);
                        continue;
                    }
                    var routes = _supervisor.GetEventRoutes(sourceSubject.ActorTypeId);
                    var destinations = EventFanoutRoutes.Build(
                        sourceSubject,
                        routes,
                        _supervisor.ActorExists(sourceSubject.ActorId));

                    var replayArrival = ReplayTransportAdmission.Admit(options, msg.Headers, msg.Data.Memory.Span, sourceSubject, destinations);

                    if (destinations.Count == 0)
                    {
                        NatsMessagingMetrics.ListenerOnlyEvents.Add(1);
                        await NatsWireResourceAccess.MessageAsync(msg!,"ack",()=>msg.AckAsync(cancellationToken: CancellationToken.None))
                            .ConfigureAwait(false);
                        replayArrival?.ConfirmAdmitted();
                        continue;
                    }

                    var delivery = EventFanoutDelivery.Create(
                        msg,
                        destinations.Count,
                        _negativeAcknowledgeDelay,
                        _actorType,
                        _logger,
                        replayArrival);
                    foreach (var destination in destinations)
                    {
                        await ScheduleOwnedBranchAsync(
                            payload,
                            destination,
                            delivery,
                            stripes,
                            stripeCount,
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    NatsMessagingMetrics.DispatchFailures.Add(1);
                    _logger.LogErrorEvent(
                        _serviceId,                        ex,                        "{Component}.{Method} "+"NATS JetStream {ActorType} owned event ingress failed.",nameof(NatsJetStreamActorConsumer),nameof(OwnedJetStreamMessageLoopAsync),                        _actorType);
                }
                finally
                {
                    if (ownerTransferred)
                        payload!.Dispose();
                    else
                        msg.Data.Dispose();
                }
            }

            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write48(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(OwnedJetStreamMessageLoopAsync), _actorType, messagesRead);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "Pooled payload ownership is explicitly transferred on successful admission; the existing finally/catch disposes untransferred messages and their source owner. Disposing admitted messages here would invalidate worker-owned memory.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask ScheduleOwnedBranchAsync(
        NatsSharedEventPayload payload,
        ActorSubject destination,
        EventFanoutDelivery delivery,
        Channel<(NatsOwnedEventMessage Msg, ActorSubject Subject, EventFanoutDelivery Delivery)>[] stripes,
        int stripeCount,
        CancellationToken cancellationToken)
    {
        NatsOwnedEventMessage? branch = null;
        var transferred = false;
        try
        {
            branch = payload.CreateBranch(destination, delivery);
            var stripe = (destination.ThreadId.GetHashCode() & 0x7FFF_FFFF) % stripeCount;
            await stripes[stripe].Writer.WriteAsync(
                (branch, destination, delivery),
                cancellationToken).ConfigureAwait(false);
            transferred = true;
        }
        catch (Exception ex)
        {
            if (!transferred)
                branch?.Dispose();
            NatsMessagingMetrics.DispatchFailures.Add(1);
            _logger.LogErrorEvent(
                _serviceId,                ex,                "{Component}.{Method} "+"Failed to schedule owned event branch for {ActorId}.",nameof(NatsJetStreamActorConsumer),nameof(ScheduleOwnedBranchAsync),                destination.ActorId);
            try
            {
                await delivery.CompleteHandoffAsync(false).ConfigureAwait(false);
            }
            catch (Exception acknowledgementException)
            {
                _logger.LogErrorEvent(
                    _serviceId,                    acknowledgementException,                    "{Component}.{Method} "+"Failed to negatively acknowledge event after scheduling failure for {ActorId}.",nameof(NatsJetStreamActorConsumer),nameof(ScheduleOwnedBranchAsync),                    destination.ActorId);
            }
        }
    }

    internal static bool TryParseActorSubject(string subject, out ActorSubject actorSubject)
    {
        try
        {
            actorSubject = subject.ToSubject();
            return true;
        }
        catch (ArgumentException)
        {
            actorSubject = default;
            return false;
        }
    }

    internal async ValueTask TerminateMalformedSubjectAsync<T>(INatsJSMsg<T> message, string subject)
    {
        NatsMessagingMetrics.MalformedJetStreamSubjectsTerminated.Add(
            1,
            new KeyValuePair<string, object?>("actor.type", _actorType.ToStringFast()));
        global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write45(_logger, null, nameof(NatsJetStreamActorConsumer), nameof(TerminateMalformedSubjectAsync), _actorType, subject);
        await NatsWireResourceAccess.MessageAsync(message!,"ack",()=>message.AckTerminateAsync(
            new AckOpts { TerminateReason = "invalid-actor-subject" },
            CancellationToken.None)).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task OwnedDispatchLoopAsync(
        ChannelReader<(NatsOwnedEventMessage Msg, ActorSubject Subject, EventFanoutDelivery Delivery)> reader)
    {
        await foreach (var (message, subject, delivery) in reader.ReadAllAsync().ConfigureAwait(false))
        {
            var accepted = false;
            try
            {
                var actor = _supervisor.Children.GetValueOrDefault(subject.ActorId);
                if (actor is null && !_cts.IsCancellationRequested)
                    throw new InvalidOperationException($"Actor not found in context children for mailbox {subject.ActorId}");
                var admission = actor is null ? ActorAdmissionResult.Rejected(ActorAdmissionReason.Stopping)
                    : await AdmitOwnedAsync(actor.Mailbox.ThreadQueues, message, subject, _cts.Token).ConfigureAwait(false);
                accepted = admission.Accepted;
                if (!admission.Accepted && !(admission.Reason == ActorAdmissionReason.Stopping && _cts.IsCancellationRequested))
                    throw new InvalidOperationException(
                        $"Mailbox rejected owned JetStream event for {subject.ActorId}: "
                        + $"{admission.Reason.ToStringFast()}.");
            }
            catch (Exception ex)
            {
                if (!accepted)
                    message.Dispose();
                NatsMessagingMetrics.DispatchFailures.Add(1);
                _logger.LogErrorEvent(
                    _serviceId,                    ex,                    "{Component}.{Method} "+"Owned event dispatch failed for {ActorId}.",nameof(NatsJetStreamActorConsumer),nameof(OwnedDispatchLoopAsync),                    subject.ActorId);
            }

            if (!accepted)
            {
                try
                {
                    await delivery.CompleteHandoffAsync(false).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    NatsMessagingMetrics.DispatchFailures.Add(1);
                    _logger.LogErrorEvent(
                        _serviceId,                        ex,                        "{Component}.{Method} "+"JetStream NAK finalization failed for {ActorId}.",nameof(NatsJetStreamActorConsumer),nameof(OwnedDispatchLoopAsync),                        subject.ActorId);
                }
            }
        }
    }

    internal static async ValueTask<ActorAdmissionResult> AdmitOwnedAsync(IActorThreadQueues queues, IActorMessage message,
        ActorSubject subject, CancellationToken stopping)
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var result = await queues.TryAdmitAsync(message, subject, stopping).ConfigureAwait(false);
                if (result.Accepted || result.Reason is not (ActorAdmissionReason.MailboxLimit or ActorAdmissionReason.GlobalMessageLimit
                    or ActorAdmissionReason.GlobalByteLimit or ActorAdmissionReason.ActorTypeMessageLimit or ActorAdmissionReason.ActorTypeByteLimit))
                    return result;
                // The transport retains its bounded owned branch. Rejected
                // admission has released its actor-budget charge; no actor lock
                // or global reservation is held while waiting for capacity.
                await Task.Delay(5, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        // Stop retains the unaccepted event in JetStream by NAK. It must not
        // deadlock on a pre-activation/observe-only mailbox or acknowledge it.
        return ActorAdmissionResult.Rejected(ActorAdmissionReason.Stopping);
    }

    /// <summary>
    /// Dispatches messages from a stripe channel to the corresponding actor mailboxes. Each message is acknowledged after successful processing.
    /// </summary>
    /// <param name="reader">The channel reader for this stripe.</param>
    /// <param name="cancellationToken">The cancellation token used to signal the loop to stop.</param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task DispatchLoopAsync(ChannelReader<(NatsMsg<byte[]> Msg, ActorSubject Subject, INatsJSMsg<byte[]>? JsMsg, bool IsRoutedMessage)> reader)
    {
        await foreach (var (msg, msgSubject, jsMsg, isRoutedMessage) in reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                var actor = _supervisor.Children.GetValueOrDefault(msgSubject.ActorId)
                    ?? throw new InvalidOperationException($"Actor not found in context children for mailbox {msgSubject.ActorId}");
                NatsActorMessage? actorMessage = new(msg);
                try
                {
                    var admission = await actor.Mailbox.ThreadQueues.TryAdmitAsync(
                        actorMessage, msgSubject, CancellationToken.None).ConfigureAwait(false);
                    if (!admission.Accepted)
                        throw new InvalidOperationException($"Mailbox rejected JetStream message for {msgSubject.ActorId}: {admission.Reason.ToStringFast()}.");
                    actorMessage = null; // Mailbox admission transfers ownership.
                }
                finally { actorMessage?.Dispose(); }
                if (!isRoutedMessage)
                {
                    await RouteEventToMailboxesAsync(msg).ConfigureAwait(false);
                    await NatsWireResourceAccess.MessageAsync(jsMsg!,"ack",()=>jsMsg!.AckAsync(cancellationToken: CancellationToken.None)).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                NatsMessagingMetrics.DispatchFailures.Add(1);
                _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"Dispatch stripe failed to deliver JetStream message for {ActorId}.",nameof(NatsJetStreamActorConsumer),nameof(DispatchLoopAsync),msgSubject.ActorId);
            }
        }
    }

    /// <summary>
    /// Drains a single dispatch stripe channel and delivers each message to the routed actor's mailbox.
    /// </summary>
    /// <param name="routeToSubject">The subject to which the event should be routed.</param>
    /// <param name="msg">The NATS message containing the event data.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "The parameter name is part of the existing published actor API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserve the existing published actor implementation signature.")]
    public async ValueTask RouteEventToAsync(ActorSubject routeToSubject, NatsMsg<byte[]> msg)
    {
        try
        {
            var stripe = (routeToSubject.ThreadId.GetHashCode() & 0x7FFF_FFFF) % _stripeChannels.Length;
            await (_stripeChannels[stripe].Writer.WriteAsync((msg, routeToSubject, null, true), _cts.Token)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"NATS JetStream {Subject} routed event failed to process. ",nameof(NatsJetStreamActorConsumer),nameof(RouteEventToAsync),routeToSubject);
        }
    }

    async ValueTask RouteEventToMailboxesAsync(NatsMsg<byte[]> message)
    {
        try
        {
            var source = message.Subject.ToSubject();
            foreach (var mailbox in _supervisor.GetEventRoutes(source.ActorTypeId))
                await RouteEventToAsync(new ActorSubject(mailbox.ActorType, mailbox.Name, source.Verb, source.EntityId), message).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            _logger.LogErrorEvent(_serviceId, error, "Error routing event from '{Subject}' to registered mailboxes.", message.Subject);
        }
    }
}
