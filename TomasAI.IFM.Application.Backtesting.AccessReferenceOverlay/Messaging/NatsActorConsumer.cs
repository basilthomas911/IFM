using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using System.Threading.Channels;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.RealtimeMailboxes;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NATS.Net;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Extensions;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Represents a Core NATS backend actor consumer for exactly one command, query, or realtime actor type.
/// </summary>
/// <remarks>
/// This class permanently binds each instance to its first <see cref="ActorType"/> and subscribes to that
/// type's subject namespace. Incoming messages are deserialized and dispatched to the appropriate backend
/// actor mailbox. <see cref="ActorType.Notify"/> is reserved for application-facing NATS event listeners;
/// durable events use the JetStream actor consumer.
/// </remarks>
/// <param name="options">The NATS consumer options containing connection configuration such as the server URL.</param>
/// <param name="logger">The logger instance used to record diagnostic and lifecycle events.</param>
public class NatsActorConsumer(
    INatsConsumerOptions options,
    ILogger logger,
    NatsConnectionManager? connectionManager = null,
    ActorAdmissionOptions? admissionOptions = null, TimeProvider? timeProvider = null,
    DurableRealtimeMailboxHub? realtimeHub = null)
    : IActorConsumer, IAsyncDisposable
{
    readonly INatsConsumerOptions _options = IsArgumentNull.Set(options);
    readonly INatsSerializer<byte[]> _deserializer = new NatsByteArrayMessageSerializer();
    readonly ILogger _logger = IsArgumentNull.Set(logger);
    readonly string _serviceId = "NatsActorConsumer";
    readonly NatsConnectionManager _connectionManager = NatsRuntimeBinding.Connection(options, connectionManager);
    readonly bool _ownsConnectionManager = NatsRuntimeBinding.OwnsConnection(options, connectionManager);
    readonly TimeProvider _clock = NatsRuntimeBinding.Clock(options, timeProvider);
    readonly ActorAdmissionOptions _admissionOptions = admissionOptions ?? new ActorAdmissionOptions();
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
    string _subscriptionSubject = default!;
    NatsSubOpts _requestOptions = default!;

    // command consumer fields...
    NatsClient? _nc;
    CancellationTokenSource _cts = new();
    Task? _loopTask;
    TaskCompletionSource _subscriptionReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool _isRunning;

    // striped dispatch channels for concurrent mailbox delivery
    Channel<(IActorMessage Msg, ActorSubject Subject)>[]? _stripeChannels;
    Channel<(IActorMessage Msg, ActorSubject Subject)>[]? _protectedStripeChannels;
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
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
            _actorType = BindActorType(_actorType, actorType);
            await StartCoreAsync(supervisor, actorType, consumerName, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Starts the NATS consumer for the specified actor type and begins processing all actor messages
    /// routed through the given supervisor.
    /// </summary>
    /// <remarks>
    /// Initializes the NATS client connection and subscribes to all messages matching the subject pattern
    /// <c>{actorType}.&gt;</c>. If the consumer is already started, the call is a no-op.
    /// <para>
    /// The <paramref name="actorType"/> determines the Core NATS messaging pattern used by the background loop:
    /// <list type="bullet">
    ///   <item><description><see cref="ActorType.Realtime"/> uses a publish-subscribe loop for
    ///   non-durable actor delivery.</description></item>
    ///   <item><description><see cref="ActorType.Query"/> and <see cref="ActorType.Command"/> use request-reply
    ///   loops to support response-based interactions.</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Regardless of actor type, all incoming messages are deserialized and posted to the matching actor's
    /// mailbox located via <see cref="IActorSupervisor.Children"/>. The background loop runs until
    /// <see cref="StopAsync"/> is called.
    /// </para>
    /// </remarks>
    /// <param name="supervisor">The actor supervisor whose children contain the target actor mailboxes.</param>
    /// <param name="actorType">The actor type that determines the NATS subject pattern and messaging pattern.</param>
    /// <returns>A <see cref="ValueTask"/> that completes once the consumer has been started.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a received message targets an actor identifier that
    /// does not exist in the supervisor's <see cref="IActorSupervisor.Children"/> collection.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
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
            ValidateEnforcedTrafficClass(actorType);
            _subscriptionSubject = string.Concat(_actorType.ToStringFast(), ".>");
            if (_nc is not null)
            {
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write21(_logger, null, nameof(NatsActorConsumer), nameof(StartCoreAsync), _actorType);
                return;
            }

            if (actorType == ActorType.Realtime && realtimeHub?.Enabled == true)
            {
                await realtimeHub.StartAsync(supervisor, cancellationToken).ConfigureAwait(false);
                _isRunning = true;
                return;
            }
            _nc = await _connectionManager.GetClientAsync(_options.Url, cancellationToken).ConfigureAwait(false);
            _cts = new CancellationTokenSource();
            var ctsRequestToken = _cts.Token;
            _requestOptions = new()
            {
                ChannelOpts = new NatsSubChannelOpts
                {
                    Capacity = GetSubscriptionCapacity(),
                    FullMode = BoundedChannelFullMode.Wait
                }
            };

            // create striped dispatch channels and start dispatcher tasks
            var dispatcherCount = Math.Max(1, _options.DispatcherCount);
            _stripeChannels = new Channel<(IActorMessage, ActorSubject)>[dispatcherCount];
            var protectedCount = actorType == ActorType.Realtime && _admissionOptions.ProtectedRealtimeActors.Length > 0
                ? Math.Min(8, dispatcherCount) : 0;
            _protectedStripeChannels = new Channel<(IActorMessage, ActorSubject)>[protectedCount];
            _dispatcherTasks = new Task[dispatcherCount + protectedCount];
            for (var i = 0; i < dispatcherCount; i++)
            {
                _stripeChannels[i] = Channel.CreateBounded<(IActorMessage, ActorSubject)>(
                    new BoundedChannelOptions(GetDispatcherCapacity())
                    {
                        SingleWriter = true,
                        SingleReader = true,
                        FullMode = BoundedChannelFullMode.Wait
                    });
                var reader = _stripeChannels[i].Reader;
                _dispatcherTasks[i] = DispatchLoopAsync(reader);
            }
            for (var i = 0; i < protectedCount; i++)
            {
                _protectedStripeChannels[i] = Channel.CreateBounded<(IActorMessage, ActorSubject)>(
                    new BoundedChannelOptions(Math.Min(64, GetDispatcherCapacity()))
                    { SingleWriter = true, SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
                _dispatcherTasks[dispatcherCount + i] = DispatchLoopAsync(_protectedStripeChannels[i].Reader);
            }

            _subscriptionReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _loopTask = RunMessageLoopAsync(ctsRequestToken);
            await _subscriptionReady.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformationEvent(_serviceId,"{Component}.{Method} "+"NATS {ActorType} consumer started with {DispatcherCount} dispatch stripes.",nameof(NatsActorConsumer),nameof(StartCoreAsync),_actorType,dispatcherCount);
        }
        catch (Exception ex)
        {
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write22(_logger, ex, nameof(NatsActorConsumer), nameof(StartCoreAsync), _actorType);
            try { await StopCoreAsync().ConfigureAwait(false); }
            catch (Exception cleanup) { global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write23(_logger, cleanup, nameof(NatsActorConsumer), nameof(StartCoreAsync)); }
            throw;
        }
    }

    /// <summary>
    /// Stops the NATS actor message consumer and releases all associated resources.
    /// </summary>
    /// <remarks>
    /// Cancels the active message loop, disposes the NATS client, and sets <see cref="IsRunning"/> to
    /// <see langword="false"/>. No further messages for the bound actor type will be consumed after this
    /// method completes. If the consumer has not been started, the call is a no-op and a debug message is logged.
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

    /// <summary>
    /// Permanently binds one backend actor consumer instance to one supported actor type.
    /// Notify subjects are consumed by application-facing NATS event listeners and never by
    /// the backend actor dispatcher.
    /// </summary>
    internal static ActorType BindActorType(ActorType boundActorType, ActorType requestedActorType)
    {
        if (requestedActorType == ActorType.Notify)
        {
            throw new InvalidOperationException(
                "ActorType.Notify is reserved for UI, console, and external NATS event listeners; "
                + "NatsActorConsumer cannot subscribe to Notify.>.");
        }

        requestedActorType.EnsureDeliveryType(
            ActorDeliveryType.NatsCore,
            nameof(NatsActorConsumer));
        if (boundActorType != ActorType.Unknown && boundActorType != requestedActorType)
        {
            throw new InvalidOperationException(
                $"This NatsActorConsumer is already bound to actor type '{boundActorType}' "
                + $"and cannot be reused for '{requestedActorType}'.");
        }

        return requestedActorType;
    }

    int GetDispatcherCapacity()
        => _options switch
        {
            NatsConsumerOptions concrete => concrete.DispatcherCapacity,
            { DispatcherCapacity: > 0 } => _options.DispatcherCapacity,
            _ => NatsConsumerOptions.ExistingDispatcherCapacity
        };

    int GetSubscriptionCapacity()
        => _options switch
        {
            NatsConsumerOptions concrete => concrete.GetSubscriptionCapacity(),
            { SubscriptionCapacity: > 0 } => _options.SubscriptionCapacity,
            _ => checked(GetDispatcherCapacity() * Math.Max(1, _options.DispatcherCount))
        };

    CoreNatsTrafficClass GetFireAndForgetTrafficClass(ActorType actorType)
        => _options.FireAndForgetTraffic?.TryGetValue(actorType, out var trafficClass) == true
            ? trafficClass
            : CoreNatsTrafficClass.Unknown;

    void ValidateEnforcedTrafficClass(ActorType actorType)
    {
        if (_admissionOptions.Mode != ActorAdmissionMode.Enforce)
            return;

        var trafficClass = GetFireAndForgetTrafficClass(actorType);
        if (trafficClass is CoreNatsTrafficClass.Unknown or CoreNatsTrafficClass.RequiredNonDurable)
        {
            throw new InvalidOperationException(
                $"Enforced Core NATS consumer {actorType} cannot start with traffic class {trafficClass}.");
        }
        if (actorType is ActorType.Command or ActorType.Query or ActorType.Function
            && trafficClass != CoreNatsTrafficClass.RequestReplyOnly)
        {
            throw new InvalidOperationException(
                $"Enforced Core NATS {actorType} traffic must be {CoreNatsTrafficClass.RequestReplyOnly}; "
                + $"configured class is {trafficClass}.");
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask StopCoreAsync()
    {
        try
        {
            if (_actorType == ActorType.Realtime && realtimeHub?.Enabled == true)
            {
                await realtimeHub.DisposeAsync().ConfigureAwait(false);
                _isRunning = false;
                return;
            }
            if (_nc is null)
            {
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write24(_logger, null, nameof(NatsActorConsumer), nameof(StopCoreAsync), _actorType);
                return;
            }

            await _cts.CancelAsync().ConfigureAwait(false);

            // Await the background loop so it observes cancellation before we dispose
            // the NATS client it is reading from, preventing use-after-dispose.
            if (_loopTask is not null)
            {
                try { await _loopTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { /* expected */ }
                catch (Exception ex) { global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write25(_logger, ex, nameof(NatsActorConsumer), nameof(StopCoreAsync)); }
            }
            _loopTask = null;

            // Complete all stripe writers so dispatchers drain remaining items and exit.
            if (_stripeChannels is not null)
            {
                foreach (var ch in _stripeChannels)
                    ch.Writer.TryComplete();
            }
            if (_protectedStripeChannels is not null)
                foreach (var ch in _protectedStripeChannels) ch.Writer.TryComplete();

            // Await all dispatcher tasks.
            if (_dispatcherTasks is not null)
            {
                try { await Task.WhenAll(_dispatcherTasks).ConfigureAwait(false); }
                catch (OperationCanceledException) { /* expected */ }
            }
            _stripeChannels = null;
            _protectedStripeChannels = null;
            _dispatcherTasks = null;

            _cts.Dispose();
            if (_ownsConnectionManager)
                await _connectionManager.DisposeAsync().ConfigureAwait(false);
            _nc = null;
            _isRunning = false;
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write26(_logger, null, nameof(NatsActorConsumer), nameof(StopCoreAsync), _actorType);
        }
        catch (Exception ex)
        {
            global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write27(_logger, ex, nameof(NatsActorConsumer), nameof(StopCoreAsync), _actorType);
            throw;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the NATS actor message consumer loop is currently running.
    /// </summary>
    /// <value><see langword="true"/> if the consumer is actively processing actor messages; otherwise, <see langword="false"/>.</value>
    public bool IsRunning => _isRunning;

    /// <summary>
    /// Runs the Core NATS message loop for request/reply and non-durable actor message types. Continuously reads messages
    /// from the NATS subscription and dispatches them to the corresponding actor mailboxes.
    /// </summary>
    /// <param name="ctsRequestToken">The cancellation token used to signal the loop to stop.</param>
    /// <returns>A <see cref="ValueTask"/> that completes when the loop exits.</returns>
    async Task RunMessageLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            switch (_actorType)
            {
                case ActorType.Realtime:
                    if (_options.UseOwnedRealtimePayloads)
                        await RealtimeMessageLoopAsync(cancellationToken).ConfigureAwait(false);
                    else
                    {
                        global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write28(_logger, null, nameof(NatsActorConsumer), nameof(RunMessageLoopAsync));
                        await PubSubMessageLoopAsync(cancellationToken).ConfigureAwait(false);
                    }
                    break;
                case ActorType.Command:
                case ActorType.Function:
                    if (_options.UseOwnedCommandPayloads)
                        await CommandMessageLoopAsync(cancellationToken).ConfigureAwait(false);
                    else
                    {
                        global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write29(_logger, null, nameof(NatsActorConsumer), nameof(RunMessageLoopAsync));
                        await PubSubMessageLoopAsync(cancellationToken).ConfigureAwait(false);
                    }
                    break;
                case ActorType.Query:
                    if (_options.UseOwnedQueryPayloads)
                        await QueryMessageLoopAsync(cancellationToken).ConfigureAwait(false);
                    else
                    {
                        global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write30(_logger, null, nameof(NatsActorConsumer), nameof(RunMessageLoopAsync));
                        await ReqReplMessageLoopAsync(cancellationToken).ConfigureAwait(false);
                    }
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _subscriptionReady.TrySetCanceled(cancellationToken);
            // Expected during shutdown.
        }
        catch (Exception ex)
        {
            _subscriptionReady.TrySetException(ex);
            throw;
        }
        finally
        {
            _subscriptionReady.TrySetException(new InvalidOperationException("NATS consumer loop stopped before subscription readiness."));
            _isRunning = false;
        }
    }

    async IAsyncEnumerable<NatsMsg<T>> SubscribeReadyAsync<T>(
        string subject, INatsDeserialize<T> serializer, NatsSubOpts opts,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var subscription = await NatsWireResourceAccess.SubjectAsync(_nc!.Connection!,"subscribe",subject,__wireSubject=>_nc!.Connection.SubscribeCoreAsync<T>(__wireSubject, serializer: serializer, opts: opts, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await using var subscriptionLease = subscription.ConfigureAwait(false);
        // PONG on this connection confirms the preceding SUB has reached the server.
        await _nc.Connection.PingAsync(cancellationToken).ConfigureAwait(false);
        _isRunning = true;
        _subscriptionReady.TrySetResult();
        await foreach (var message in subscription.Msgs.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return message;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "Pooled payload ownership is explicitly transferred on successful admission; the existing finally/catch disposes untransferred messages and their source owner. Disposing admitted messages here would invalidate worker-owned memory.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask RealtimeMessageLoopAsync(CancellationToken cancellationToken)
    {
        var stripes = _stripeChannels!;
        _logger.LogInformationEvent(
            _serviceId,            "{Component}.{Method} "+"NATS realtime consumer started with shared owned pooled payloads",nameof(NatsActorConsumer),nameof(RealtimeMessageLoopAsync));

        await foreach (NatsMsg<NatsMemoryOwner<byte>> msg in SubscribeReadyAsync<NatsMemoryOwner<byte>>(
            _subscriptionSubject,
            serializer: NatsDefaultSerializer<NatsMemoryOwner<byte>>.Default,
            opts: _requestOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            NatsSharedEventPayload? payload = null;
            var ownerTransferred = false;
            try
            {
                msg.EnsureSuccess();
                if (msg.Data.Memory.IsEmpty)
                    continue;

                var source = msg.Subject.ToSubject();
                payload = new NatsSharedEventPayload(msg.Data, global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Extract(msg.Headers), source, msg.Headers);
                ownerTransferred = true;
                var destinations = BuildPubSubDestinations(_supervisor, _actorType, source);
                if (destinations.Count == 0)
                {
                    NatsMessagingMetrics.DispatchFailures.Add(1);
                    _logger.LogErrorEvent(
                        _serviceId,                        "{Component}.{Method} "+"NATS realtime message rejected because its primary actor {ActorId} is not registered.",nameof(NatsActorConsumer),nameof(RealtimeMessageLoopAsync),                        source.ActorId);
                    continue;
                }

                NatsMessagingMetrics.Received.Add(1);
                var replayArrival = ReplayTransportAdmission.Admit(options, msg.Headers, msg.Data.Memory.Span, source, destinations);
                foreach (var destination in destinations)
                {
                    NatsOwnedEventMessage? branch = null;
                    var branchTransferred = false;
                    try
                    {
                        branch = payload.CreateBranch(destination);
                        var dispatch = _protectedStripeChannels is { Length: > 0 } protectedChannels
                            && _admissionOptions.IsProtectedRealtime(destination) ? protectedChannels : stripes;
                        var stripe = (destination.ThreadId.GetHashCode() & 0x7FFF_FFFF) % dispatch.Length;
                        await dispatch[stripe].Writer.WriteAsync(
                            (branch, destination),
                            cancellationToken).ConfigureAwait(false);
                        branchTransferred = true;
                    }
                    finally
                    {
                        if (!branchTransferred)
                            branch?.Dispose();
                    }
                }
                replayArrival?.ConfirmAdmitted();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                NatsMessagingMetrics.DispatchFailures.Add(1);
                _logger.LogErrorEvent(
                    _serviceId,                    ex,                    "{Component}.{Method} "+"NATS realtime consumer failed before ownership transfer.",nameof(NatsActorConsumer),nameof(RealtimeMessageLoopAsync));
            }
            finally
            {
                if (ownerTransferred)
                    payload!.Dispose();
                else
                    msg.Data.Dispose();
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "This transport boundary keeps ownership transfer, cancellation, and cleanup in one lexical scope so admission cannot outlive its cleanup contract.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask PubSubMessageLoopAsync(CancellationToken ctsRequestToken)
    {
        var stripes = _stripeChannels!;
        _logger.LogInformationEvent(_serviceId,"{Component}.{Method} "+"{ActorType} consumer started",nameof(NatsActorConsumer),nameof(PubSubMessageLoopAsync),_actorType);
        while (!ctsRequestToken.IsCancellationRequested)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write31(_logger, null, nameof(NatsActorConsumer), nameof(PubSubMessageLoopAsync), _actorType);
            var messagesRead = 0;
            await foreach (var msg in SubscribeReadyAsync(_subscriptionSubject, serializer: _deserializer, opts: _requestOptions, cancellationToken: ctsRequestToken).ConfigureAwait(false))
            {
                try
                {
                    if (msg.Data is null)
                        continue;
                    msg.EnsureSuccess();
                    messagesRead++;
                    NatsMessagingMetrics.Received.Add(1);
                    NatsMessagingMetrics.RecordLegacyPayloadCopy(msg.Data.Length);
                    if (_logger.IsEnabled(LogLevel.Debug))
                        NatsAdditionalDiagnosticLog.Received(_logger,nameof(NatsActorConsumer),nameof(PubSubMessageLoopAsync),_actorType,msg.Subject);

                    // parse subject and route to a dispatch stripe by entity hash.
                    // Same entity always maps to the same stripe, preserving per-entity FIFO ordering.
                    var msgSubject = msg.Subject.ToSubject();
                    var destinations = BuildPubSubDestinations(_supervisor, _actorType, msgSubject);
                    if (destinations.Count == 0)
                    {
                        NatsMessagingMetrics.DispatchFailures.Add(1);
                        _logger.LogErrorEvent(
                            _serviceId,                            "{Component}.{Method} "+"NATS realtime message rejected because its primary actor {ActorId} is not registered.",nameof(NatsActorConsumer),nameof(PubSubMessageLoopAsync),                            msgSubject.ActorId);
                        continue;
                    }

                    var replayArrival = ReplayTransportAdmission.Admit(options, msg.Headers, msg.Data, msgSubject, destinations);
                    foreach (var destination in destinations)
                    {
                        var dispatch = _protectedStripeChannels is { Length: > 0 } protectedChannels
                            && _admissionOptions.IsProtectedRealtime(destination) ? protectedChannels : stripes;
                        var stripe = (destination.ThreadId.GetHashCode() & 0x7FFF_FFFF) % dispatch.Length;
                        NatsActorMessage? pendingMessage = new(msg, destination);
                        try
                        {
                            await dispatch[stripe].Writer.WriteAsync(
                                (pendingMessage, destination), ctsRequestToken).ConfigureAwait(false);
                            pendingMessage = null; // The dispatch stripe owns the admitted message.
                        }
                        finally
                        {
                            pendingMessage?.Dispose();
                        }
                    }
                    replayArrival?.ConfirmAdmitted();
                }
                catch (OperationCanceledException ex)
                {
                    _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"NATS consumer cancellation requested while processing {Subject}; stopping message loop.",nameof(NatsActorConsumer),nameof(PubSubMessageLoopAsync),msg.Subject);
                }
                catch (Exception ex)
                {
                    _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"NATS consumer failed to process message for {Subject}.",nameof(NatsActorConsumer),nameof(PubSubMessageLoopAsync),msg.Subject);
                }
            }
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write32(_logger, null, nameof(NatsActorConsumer), nameof(PubSubMessageLoopAsync), _actorType, messagesRead);
        }
    }

    /// <summary>
    /// Resolves Core publish-subscribe destinations. Realtime events include their
    /// required primary actor and all registered realtime routes. Legacy command
    /// diagnostics retain their single explicitly addressed destination.
    /// </summary>
    internal static IReadOnlyList<ActorSubject> BuildPubSubDestinations(
        IActorSupervisor supervisor,
        ActorType actorType,
        ActorSubject source)
    {
        if (actorType != ActorType.Realtime)
            return [source];
        if (!supervisor.ActorExists(source.ActorId))
            return [];

        return EventFanoutRoutes.BuildRealtime(
            source,
            supervisor.GetRealtimeRoutes(source.ActorTypeId),
            includePrimary: true);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "Pooled payload ownership is explicitly transferred on successful admission; the existing finally/catch disposes untransferred messages and their source owner. Disposing admitted messages here would invalidate worker-owned memory.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask CommandMessageLoopAsync(CancellationToken cancellationToken)
    {
        var stripes = _stripeChannels!;
        var stripeCount = stripes.Length;
        _logger.LogInformationEvent(_serviceId,"{Component}.{Method} "+"NATS command consumer started with owned pooled payloads",nameof(NatsActorConsumer),nameof(CommandMessageLoopAsync));

        await foreach (NatsMsg<NatsMemoryOwner<byte>> msg in SubscribeReadyAsync<NatsMemoryOwner<byte>>(
            _subscriptionSubject,
            serializer: NatsDefaultSerializer<NatsMemoryOwner<byte>>.Default,
            opts: _requestOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            var owner = msg.Data;
            NatsOwnedCommandMessage? actorMessage = null;
            var queued = false;
            try
            {
                msg.EnsureSuccess();
                var subject = msg.Subject.ToSubject();
                actorMessage = new NatsOwnedCommandMessage(msg, subject, _clock);
                var replayArrival = ReplayTransportAdmission.Admit(options, msg.Headers, msg.Data.Memory.Span, subject, [subject]);
                var stripe = (subject.ThreadId.GetHashCode() & 0x7FFF_FFFF) % stripeCount;

                await stripes[stripe].Writer.WriteAsync(
                    (actorMessage, subject),
                    cancellationToken).ConfigureAwait(false);

                queued = true;
                replayArrival?.ConfirmAdmitted();
                NatsMessagingMetrics.Received.Add(1);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                NatsMessagingMetrics.DispatchFailures.Add(1);
                _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"NATS command consumer failed before ownership transfer.",nameof(NatsActorConsumer),nameof(CommandMessageLoopAsync));
            }
            finally
            {
                if (!queued && actorMessage is not null)
                    actorMessage.Dispose();
                else if (actorMessage is null)
                    owner.Dispose();
            }
        }
    }

    /// <summary>
    /// Runs the request-reply message loop for response-based actor message types, including query and
    /// command-request messages. Continuously reads messages from the NATS subscription and dispatches
    /// them to the corresponding actor mailboxes for request-reply processing.
    /// </summary>
    /// <param name="ctsRequestToken">The cancellation token used to signal the loop to stop.</param>
    /// <returns>A <see cref="ValueTask"/> that completes when the loop exits.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask ReqReplMessageLoopAsync(CancellationToken ctsRequestToken)
    {
        var stripes = _stripeChannels!;
        var stripeCount = stripes.Length;
        _logger.LogInformationEvent(_serviceId,"{Component}.{Method} "+"{ActorType} consumer started",nameof(NatsActorConsumer),nameof(ReqReplMessageLoopAsync),_actorType);
        while (!ctsRequestToken.IsCancellationRequested)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write33(_logger, null, nameof(NatsActorConsumer), nameof(ReqReplMessageLoopAsync), _actorType);
            var messagesRead = 0;
            await foreach (var msg in SubscribeReadyAsync(_subscriptionSubject, serializer: _deserializer, opts: _requestOptions, cancellationToken: ctsRequestToken).ConfigureAwait(false))
            {
                try
                {
                    if (msg.Data is null)
                        continue;
                    msg.EnsureSuccess();
                    messagesRead++;
                    NatsMessagingMetrics.Received.Add(1);
                    NatsMessagingMetrics.RecordLegacyPayloadCopy(msg.Data.Length);
                    if (_logger.IsEnabled(LogLevel.Debug))
                        NatsAdditionalDiagnosticLog.Received(_logger,nameof(NatsActorConsumer),nameof(ReqReplMessageLoopAsync),_actorType,msg.Subject);

                    // parse subject and route to a dispatch stripe by entity hash.
                    var msgSubject = msg.Subject.ToSubject();
                    var stripe = (msgSubject.ThreadId.GetHashCode() & 0x7FFF_FFFF) % stripeCount;
                    NatsActorMessage? pendingMessage = new(msg);
                    var replayArrival = ReplayTransportAdmission.Admit(options, msg.Headers, msg.Data, msgSubject, [msgSubject]);
                    try
                    {
                        await stripes[stripe].Writer.WriteAsync((pendingMessage, msgSubject), ctsRequestToken).ConfigureAwait(false);
                        pendingMessage = null; // The dispatch stripe owns the admitted message.
                        replayArrival?.ConfirmAdmitted();
                    }
                    finally
                    {
                        pendingMessage?.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"NATS consumer failed to process message for {Subject}.",nameof(NatsActorConsumer),nameof(ReqReplMessageLoopAsync),msg.Subject);
                }
            }
            if (_logger.IsEnabled(LogLevel.Debug))
                global::TomasAI.IFM.Framework.Messaging.NatsJetStream.PersistenceDiagnosticLog.Write34(_logger, null, nameof(NatsActorConsumer), nameof(ReqReplMessageLoopAsync), _actorType, messagesRead);
        }
    }

    /// <summary>
    /// Drains a single dispatch stripe channel and delivers each message to the target actor's mailbox.
    /// One instance runs per stripe, enabling concurrent delivery across entities on different stripes
    /// while preserving per-entity FIFO ordering within each stripe.
    /// </summary>
    /// <param name="reader">The channel reader for this stripe.</param>
    /// <param name="cancellationToken">The cancellation token used to signal the loop to stop.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async Task DispatchLoopAsync(ChannelReader<(IActorMessage Msg, ActorSubject Subject)> reader)
    {
        try
        {
            await foreach (var (msg, msgSubject) in reader.ReadAllAsync().ConfigureAwait(false))
            {
                var transferred = false;
                var settled = false;
                try
                {
                    var actor = _supervisor.Children.GetValueOrDefault(msgSubject.ActorId);
                    var protectedInput = _admissionOptions.IsProtectedRealtime(msgSubject);
                    var admission = protectedInput
                        ? await NatsProtectedRealtimeDelivery.AdmitAsync(_supervisor, msg, msgSubject, _cts.Token).ConfigureAwait(false)
                        : await (actor ?? throw new InvalidOperationException(string.Concat("Actor not found in context children for mailbox ", msgSubject.ActorId.ToString())))
                            .Mailbox.ThreadQueues.TryAdmitAsync(msg, msgSubject, CancellationToken.None).ConfigureAwait(false);
                    if (!admission.Accepted)
                    {
                        settled = true;
                        await NatsTransportOverload.SettleCoreRejectionAsync(
                            msg,
                            _actorType,
                            admission.Reason,
                            _admissionOptions.OverloadErrorCode,
                            protectedInput ? CoreNatsTrafficClass.RequiredNonDurable : GetFireAndForgetTrafficClass(_actorType),
                            _logger).ConfigureAwait(false);
                        continue;
                    }
                    transferred = true;
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    // Owned pending inputs are released by finally; session startup/history repair
                    // requalifies interrupted intervals before they can be used for trading.
                }
                catch (Exception ex)
                {
                    NatsMessagingMetrics.DispatchFailures.Add(1);
                    _logger.LogErrorEvent(_serviceId,ex,"{Component}.{Method} "+"Dispatch stripe failed to deliver message for {ActorId}.",nameof(NatsActorConsumer),nameof(DispatchLoopAsync),msgSubject.ActorId);
                }
                finally
                {
                    if (!transferred && !settled)
                        msg.Dispose();
                }
            }
        }
        finally
        {
            while (reader.TryRead(out var pending))
                pending.Msg.Dispose();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2000", Justification = "Pooled payload ownership is explicitly transferred on successful admission; the existing finally/catch disposes untransferred messages and their source owner. Disposing admitted messages here would invalidate worker-owned memory.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    async ValueTask QueryMessageLoopAsync(CancellationToken cancellationToken)
    {
        var stripes = _stripeChannels!;
        var stripeCount = stripes.Length;
        _logger.LogInformationEvent(
            _serviceId,            "{Component}.{Method} "+"NATS query consumer started with owned pooled payloads",nameof(NatsActorConsumer),nameof(QueryMessageLoopAsync));

        await foreach (NatsMsg<NatsMemoryOwner<byte>> msg in SubscribeReadyAsync<NatsMemoryOwner<byte>>(
            _subscriptionSubject,
            serializer: NatsDefaultSerializer<NatsMemoryOwner<byte>>.Default,
            opts: _requestOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            var owner = msg.Data;
            NatsOwnedQueryMessage? actorMessage = null;
            var queued = false;
            try
            {
                msg.EnsureSuccess();
                var subject = msg.Subject.ToSubject();
                actorMessage = new NatsOwnedQueryMessage(msg, subject, _clock);
                var replayArrival = ReplayTransportAdmission.Admit(options, msg.Headers, msg.Data.Memory.Span, subject, [subject]);
                var stripe = (subject.ThreadId.GetHashCode() & 0x7FFF_FFFF) % stripeCount;

                await stripes[stripe].Writer.WriteAsync(
                    (actorMessage, subject),
                    cancellationToken).ConfigureAwait(false);

                queued = true;
                replayArrival?.ConfirmAdmitted();
                NatsMessagingMetrics.Received.Add(1);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                NatsMessagingMetrics.DispatchFailures.Add(1);
                _logger.LogErrorEvent(
                    _serviceId,                    ex,                    "{Component}.{Method} "+"NATS query consumer failed before ownership transfer.",nameof(NatsActorConsumer),nameof(QueryMessageLoopAsync));
            }
            finally
            {
                if (!queued && actorMessage is not null)
                    actorMessage.Dispose();
                else if (actorMessage is null)
                    owner.Dispose();
            }
        }
    }
}
