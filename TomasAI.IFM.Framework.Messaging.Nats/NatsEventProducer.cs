using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Provides a NATS-backed compatibility base for the domain event producers that implement
/// <see cref="IEventProducer"/>.
/// </summary>
/// <remarks>
/// The parameterless constructor intentionally leaves transport publishing disabled for BDD tests.
/// The standard constructor publishes through core NATS. The JetStream-enabled constructor also
/// publishes entity-scoped events through JetStream so legacy producers can retain the same durable
/// event path as actor event contexts.
/// </remarks>
public abstract class NatsEventProducer : IEventProducer, IAsyncDisposable
{
    private int _disposeStarted;
    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly IRealtimeSessionRecorder? _sessionRecorder;
    private readonly IRealtimePublicationCapture? _realtimeCapture;
    private readonly bool _runtimeBound;
    /// <summary>Releases owned producers and startup gates after the host stops dispatching.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0) return;
        try
        {
            if (_producer is not null) await _producer.DisposeAsync().ConfigureAwait(false);
            if (_jetStreamProducer is not null) await _jetStreamProducer.DisposeAsync().ConfigureAwait(false);
        }
        finally { _producerStartLock.Dispose(); _jetStreamStartLock.Dispose(); }
        GC.SuppressFinalize(this);
    }

    private static readonly ConcurrentDictionary<(Type EventType, Type EntityIdType), MethodInfo>
        _jetStreamSendMethods = [];

    private static readonly MethodInfo _jetStreamSendMethod = typeof(NatsJetStreamActorProducer)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public)
        .Single(method =>
            string.Equals(method.Name,nameof(NatsJetStreamActorProducer.SendAsync),StringComparison.Ordinal) &&
            method.IsGenericMethodDefinition &&
            method.GetGenericArguments().Length == 2 &&
            method.GetParameters().Length == 2);

    private readonly NatsActorProducer? _producer;
    private readonly NatsJetStreamActorProducer? _jetStreamProducer;
    private readonly ILogger? _logger;
    private readonly string _producerName;
    private readonly SemaphoreSlim _producerStartLock = new(1, 1);
    private readonly SemaphoreSlim _jetStreamStartLock = new(1, 1);

    /// <summary>
    /// Initializes a transport-free producer for BDD and unit-test use.
    /// </summary>
    protected NatsEventProducer()
    {
        _producerName = GetType().Name;
    }

    /// <summary>
    /// Initializes a compatibility producer that publishes events through core NATS.
    /// </summary>
    /// <param name="options">Core NATS producer configuration.</param>
    /// <param name="logger">Logger used for transport diagnostics.</param>
    protected NatsEventProducer(INatsProducerOptions options, ILogger logger, TimeProvider? timeProvider = null,
        IRealtimePublicationCapture? realtimeCapture = null, IRealtimeSessionRecorder? sessionRecorder = null, Func<IActorSupervisor>? sessionSupervisor = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _producerName = GetType().Name;
        _clock = NatsRuntimeBinding.Clock(options, timeProvider);
        _runtimeBound = options is INatsRuntimeBinding;
        _sessionRecorder = sessionRecorder;
        _realtimeCapture = realtimeCapture;
        _producer = new NatsActorProducer(options, logger, timeProvider: _clock, realtimeCapture: realtimeCapture, sessionRecorder: sessionRecorder, sessionSupervisor: sessionSupervisor);
        _logger.LogInformationEvent(_producerName,"{Component}.{Method} "+"successfully initialized",nameof(NatsEventProducer),nameof(NatsEventProducer));
    }

    /// <summary>
    /// Initializes a compatibility producer that publishes through both core NATS and NATS JetStream.
    /// </summary>
    /// <param name="options">Core NATS producer configuration.</param>
    /// <param name="jetStreamOptions">NATS JetStream producer configuration.</param>
    /// <param name="loggerFactory">Factory used to create transport-specific loggers.</param>
    protected NatsEventProducer(
        INatsProducerOptions options,
        INatsJetStreamProducerOptions jetStreamOptions,
        ILoggerFactory loggerFactory, TimeProvider? timeProvider = null,
        IRealtimePublicationCapture? realtimeCapture = null, IRealtimeSessionRecorder? sessionRecorder = null, Func<IActorSupervisor>? sessionSupervisor = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(jetStreamOptions);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _producerName = GetType().Name;
        _logger = loggerFactory.CreateLogger(_producerName);
        _clock = NatsRuntimeBinding.Clock(options, timeProvider);
        _runtimeBound = options is INatsRuntimeBinding;
        _ = NatsRuntimeBinding.Clock(jetStreamOptions, _clock);
        if (options is INatsRuntimeBinding coreBinding)
        {
            if (jetStreamOptions is not INatsRuntimeBinding durableBinding ||
                !ReferenceEquals(coreBinding.ConnectionManager, durableBinding.ConnectionManager))
                throw new InvalidOperationException("Core and JetStream runtime bindings must share one connection owner.");
        }
        else if (jetStreamOptions is INatsRuntimeBinding)
            throw new InvalidOperationException("Core and JetStream runtime bindings cannot mix scoped and default owners.");
        _sessionRecorder = sessionRecorder;
        _realtimeCapture = realtimeCapture;
        _producer = new NatsActorProducer(options, loggerFactory.CreateLogger<NatsActorProducer>(), timeProvider: _clock, realtimeCapture: realtimeCapture, sessionRecorder: sessionRecorder, sessionSupervisor: sessionSupervisor);
        _jetStreamProducer = new NatsJetStreamActorProducer(
            jetStreamOptions,
            loggerFactory.CreateLogger<NatsJetStreamActorProducer>(), timeProvider: _clock, sessionRecorder: sessionRecorder, sessionSupervisor: sessionSupervisor);
        _logger.LogInformationEvent(_producerName,"{Component}.{Method} "+"successfully initialized",nameof(NatsEventProducer),nameof(NatsEventProducer));
    }

    /// <summary>
    /// Posts an event to its NATS actor route.
    /// </summary>
    /// <param name="event">Event to publish.</param>
    /// <returns>A task representing the publish operation.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1716", Justification = "Preserve the existing published actor member name.")]
    public abstract Task PostEventAsync(IEvent @event);

    /// <summary>
    /// Sends an event to the route supplied by the event or derived from its public
    /// <c>Actor</c>/<c>Verb</c> constants and the supplied event key.
    /// </summary>
    /// <typeparam name="TKey">Event key type.</typeparam>
    /// <typeparam name="TEvent">Concrete event type.</typeparam>
    /// <param name="eventKey">Key used as the actor subject entity identifier.</param>
    /// <param name="eventValue">Event to publish.</param>
    /// <returns>A task representing the publish operation.</returns>
    protected Task SendEventAsync<TKey, TEvent>(TKey eventKey, TEvent eventValue)
        where TEvent : class, IEvent
        => PublishEventAsync("SendEventAsync", eventKey, eventValue);

    /// <summary>
    /// Streams an event to the route supplied by the event or derived from its public
    /// <c>Actor</c>/<c>Verb</c> constants and the supplied event key.
    /// </summary>
    /// <typeparam name="TKey">Event key type.</typeparam>
    /// <typeparam name="TEvent">Concrete event type.</typeparam>
    /// <param name="eventKey">Key used as the actor subject entity identifier.</param>
    /// <param name="eventValue">Event to publish.</param>
    /// <returns>A task representing the publish operation.</returns>
    protected Task StreamEventAsync<TKey, TEvent>(TKey eventKey, TEvent eventValue)
        where TEvent : class, IEvent
        => PublishEventAsync("StreamEventAsync", eventKey, eventValue);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    private async Task PublishEventAsync<TKey, TEvent>(string operation, TKey eventKey, TEvent eventValue)
        where TEvent : class, IEvent
    {
        // Parameterless construction is the established transport-free BDD test mode.
        if (_producer is null && _jetStreamProducer is null)
            return;

        ActorSubject subject;
        try
        {
            subject = PrepareEvent(operation, eventKey, eventValue, _clock);
        }
        catch (Exception ex)
        {
            _logger?.LogErrorEvent(
                _producerName,
                ex,
                "{Operation}: failed to prepare event {EventName}",
                operation,
                eventValue?.GetType().Name ?? "Unknown");
            if (_runtimeBound || _sessionRecorder?.Enabled == true || _realtimeCapture?.Enabled == true) throw;
            return;
        }

        switch (subject.ActorType.GetDeliveryType())
        {
            case ActorDeliveryType.NatsCore:
                await PublishCoreAsync(operation, subject, eventValue).ConfigureAwait(false);
                break;
            case ActorDeliveryType.NatsJetStream:
                await PublishJetStreamAsync(operation, subject, eventValue).ConfigureAwait(false);
                break;
            default:
                if (_runtimeBound) throw new InvalidOperationException("The scoped runtime event has no supported transport.");
                if (_logger is not null) NatsAdditionalDiagnosticLog.MissingTransport(_logger, _producerName, subject.ActorType);
                break;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    private async Task PublishCoreAsync<TEvent>(string operation, ActorSubject subject, TEvent eventValue)
        where TEvent : class, IEvent
    {
        try
        {
            if (_producer is null)
                throw new InvalidOperationException("A Core NATS producer is not configured.");
            await EnsureProducerStartedAsync(subject.ActorId).ConfigureAwait(false);
            await _producer.SendAsync<TEvent>(subject, eventValue).ConfigureAwait(false);
            _logger?.LogInformationEvent(_producerName, "produce: {Subject}", subject);
        }
        catch (Exception ex)
        {
            _logger?.LogErrorEvent(
                _producerName,
                ex,
                "{Operation}: failed to publish event {EventName} to core NATS subject {Subject}",
                operation,
                eventValue.EventName ?? eventValue.GetType().Name,
                subject);
            if (_runtimeBound || _sessionRecorder?.Enabled == true || _realtimeCapture?.Enabled == true) throw;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "The transport boundary records delivery failures or requests redelivery; one failed delivery or shutdown cleanup must not terminate unrelated messaging.")]
    private async Task PublishJetStreamAsync<TEvent>(string operation, ActorSubject subject, TEvent eventValue)
        where TEvent : class, IEvent
    {
        try
        {
            if (_jetStreamProducer is null)
                throw new InvalidOperationException("A JetStream producer is not configured.");
            if (!TryGetEntityIdType(eventValue.GetType(), out var entityIdType))
            {
                throw new InvalidOperationException(
                    $"Durable event {eventValue.GetType().Name} must implement IEvent<TEntityId>.");
            }

            await EnsureJetStreamProducerStartedAsync(subject.ActorId).ConfigureAwait(false);

            var sendMethod = _jetStreamSendMethods.GetOrAdd(
                (eventValue.GetType(), entityIdType),
                static key => _jetStreamSendMethod.MakeGenericMethod(key.EventType, key.EntityIdType));
            var sendTask = (ValueTask)sendMethod.Invoke(
                _jetStreamProducer,
                [subject, eventValue])!;
            await sendTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (ex is TargetInvocationException { InnerException: not null } invocationException)
                ex = invocationException.InnerException;

            _logger?.LogErrorEvent(
                _producerName,
                ex,
                "{Operation}: failed to publish event {EventName} to JetStream subject {Subject}",
                operation,
                eventValue.EventName ?? eventValue.GetType().Name,
                subject);
            if (_runtimeBound || _sessionRecorder?.Enabled == true || _realtimeCapture?.Enabled == true) throw;
        }
    }

    private async ValueTask EnsureProducerStartedAsync(ActorMailboxId mailboxId)
    {
        if (_producer!.IsRunning)
            return;

        await _producerStartLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_producer.IsRunning)
                await _producer.StartAsync(mailboxId).ConfigureAwait(false);
        }
        finally
        {
            _producerStartLock.Release();
        }
    }

    private async ValueTask EnsureJetStreamProducerStartedAsync(ActorMailboxId mailboxId)
    {
        if (_jetStreamProducer!.IsRunning)
            return;

        await _jetStreamStartLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_jetStreamProducer.IsRunning)
                await _jetStreamProducer.StartAsync(mailboxId).ConfigureAwait(false);
        }
        finally
        {
            _jetStreamStartLock.Release();
        }
    }

    internal static ActorSubject PrepareEvent<TKey>(string operation, TKey eventKey, IEvent eventValue, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(eventValue);
        if (string.IsNullOrWhiteSpace(eventValue.EventSource))
        {
            throw new InvalidOperationException(
                $"{operation}: {eventValue.GetType().Name}.EventSource is empty");
        }

        eventValue.CheckForEmptyCommandId();
        var subject = ResolveSubject(eventValue, eventKey);
        EventInitHelper.SetProperty(eventValue, nameof(IEvent.Subject), subject);
        if (eventValue.Id == Guid.Empty)
            EventInitHelper.SetProperty(eventValue, nameof(IEvent.Id), Guid.NewGuid());
        var origin = MessageOrigins.ForPublication(eventValue, timeProvider ?? TimeProvider.System);
        if (eventValue.ReceivedOn == default && origin is not null)
            EventInitHelper.SetProperty(eventValue, nameof(IEvent.ReceivedOn), origin.OriginatedAtUtc.UtcDateTime);
        return subject;
    }

    internal static ActorSubject ResolveSubject<TKey>(IEvent @event, TKey eventKey)
    {
        if (IsValid(@event.Subject, requireEntityId: true))
            return @event.Subject;

        var eventType = @event.GetType();
        var actor = GetPublicStaticRouteValue(eventType, "Actor");
        var verb = GetPublicStaticRouteValue(eventType, "Verb");
        var entityId = eventKey is IActorEntityId actorEntityId
            ? actorEntityId.Format()
            : Convert.ToString(eventKey, CultureInfo.InvariantCulture);

        if (string.IsNullOrWhiteSpace(actor))
            throw new InvalidOperationException($"{eventType.Name} does not expose a valid public static Actor route.");
        if (string.IsNullOrWhiteSpace(verb))
            throw new InvalidOperationException($"{eventType.Name} does not expose a valid public static Verb route.");
        if (string.IsNullOrWhiteSpace(entityId))
            throw new InvalidOperationException($"{eventType.Name} event key is empty.");

        return new ActorSubject(ActorType.Event, actor, verb, entityId);
    }

    internal static bool IsValid(ActorSubject subject, bool requireEntityId)
        => subject.ActorType != ActorType.Unknown &&
           !string.IsNullOrWhiteSpace(subject.Name) &&
           !subject.Name.Equals("none", StringComparison.OrdinalIgnoreCase) &&
           !string.IsNullOrWhiteSpace(subject.Verb) &&
           !subject.Verb.Equals("none", StringComparison.OrdinalIgnoreCase) &&
           (!requireEntityId ||
            (!string.IsNullOrWhiteSpace(subject.EntityId) &&
             !subject.EntityId.Equals("none", StringComparison.OrdinalIgnoreCase)));

    // Only literal values are immutable. Other members retain reflection's current-value/exception behavior.
    static readonly ConcurrentDictionary<(Type, string), Func<string?>> RouteReaders = new();

    internal static string? GetPublicStaticRouteValue(Type eventType, string memberName)
        => RouteReaders.GetOrAdd((eventType, memberName), static key =>
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
            var field = key.Item1.GetField(key.Item2, flags);
            if (field is { IsLiteral: true, FieldType: var fieldType } && fieldType == typeof(string)
                && field.GetRawConstantValue() is string value)
                return () => value;
            return () => ReadPublicStaticRouteValue(key.Item1, key.Item2);
        })();

    static string? ReadPublicStaticRouteValue(Type eventType, string memberName)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        if (eventType.GetField(memberName, flags)?.GetValue(null) is string fieldValue)
            return fieldValue;
        if (eventType.GetProperty(memberName, flags)?.GetValue(null) is string propertyValue)
            return propertyValue;
        return null;
    }

    private static bool TryGetEntityIdType(Type eventType, out Type entityIdType)
    {
        var entityEventContract = eventType.GetInterfaces().FirstOrDefault(contract =>
            contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEvent<>));
        entityIdType = entityEventContract?.GetGenericArguments()[0] ?? default!;
        return entityEventContract is not null;
    }
}
