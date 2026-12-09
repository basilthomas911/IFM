
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Event.Extensions;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Event;
using TomasAI.IFM.Domain.MarketData.Feed.Event.Extensions;
using TomasAI.IFM.Domain.MarketData.Feed.Command.Extensions;
using NATS.Client.Core;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Command.Model;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Command.State;
using global::TomasAI.IFM.Shared.EventModelActor;
using global::TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ServiceApi;
using ApplicationMarketDataApi = TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi;

namespace TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Event.Actor;

/// <summary>
/// Represents an event actor responsible for processing futures bar data events within the actor system. Provides
/// mechanisms for parsing incoming messages, handling event execution, managing actor state, and reporting errors
/// specific to futures bar data events.
/// </summary>
/// <param name="supervisor">The actor supervisor that manages actor lifecycle and coordinates event processing within the system. Cannot be
/// null.</param>
/// <param name="_logger">The _logger used to record diagnostic and operational information for the futures bar data event actor. Cannot be null.</param>
public class FuturesBarDataEventActor(IEventActorContext<FuturesBarDataEventActor> actorContext)
    : BaseEventActor<FuturesBarDataEventActor>(actorContext, actorContext.Logger)
{
    public const string Actor = "FuturesBarDataEvent";

    /// <summary>Gets the typed event context supplied at construction.</summary>
    protected IFuturesBarDataEventContext EventContext { get; } = IsArgumentNull.Named(actorContext as IFuturesBarDataEventContext, nameof(actorContext))!;
    readonly ILogger<FuturesBarDataEventActor> _logger = IsArgumentNull.Set(actorContext.Logger);
    readonly FuturesBarDataEventParameters _eventParameters = new(
        ((IFuturesBarDataEventContext)actorContext).FuturesBarDataTimer, ((IFuturesBarDataEventContext)actorContext).MarketDataApi, ((IFuturesBarDataEventContext)actorContext).StatusConsoleWriter, actorContext.Logger, ((IFuturesBarDataEventContext)actorContext).BusinessClock);
    readonly IReadOnlyDictionary<Type, Func<IEvent, IFuturesBarDataEventContext, IEventActorContext, IEventActorContext, FuturesBarDataEventParameters, ILogger<FuturesBarDataEventActor>, ValueTask<bool>>> _receiveMap = new Dictionary<Type, Func<IEvent, IFuturesBarDataEventContext, IEventActorContext, IEventActorContext, FuturesBarDataEventParameters, ILogger<FuturesBarDataEventActor>, ValueTask<bool>>>()
    {
        [typeof(FuturesBarDataStreamingStartedEvent)] = async (evt, context, commandApi, eventApi, eventParams, logger) =>
        {
            var e = (evt as FuturesBarDataStreamingStartedEvent)!;
            return await (e.ExecuteAsync(context, commandApi, eventApi, eventParams, logger)).ConfigureAwait(false);
        },

        [typeof(FuturesBarDataStreamingStoppedEvent)] = async (evt, context, _, eventApi, eventParams, logger) =>
        {
            var e = (evt as FuturesBarDataStreamingStoppedEvent)!;
            return await (e.ExecuteAsync(context, eventApi, eventParams, logger)).ConfigureAwait(false);
        },
        [typeof(FuturesBarDataInsertedEvent)] = static (value, context, commandApi, eventApi, parameters, logger) =>
            ((FuturesBarDataInsertedEvent)value).ExecuteAsync(context, commandApi, eventApi, parameters, logger),
        [typeof(FuturesBarDataDeletedEvent)] = static (value, context, commandApi, eventApi, parameters, logger) =>
            ((FuturesBarDataDeletedEvent)value).ExecuteAsync(context, commandApi, eventApi, parameters, logger)
    };

    protected override ValueTask OnStartup(IEventActorContext<FuturesBarDataEventActor> context)
    {
        _ = EventContext;
        _ = EventContext;
        return ValueTask.CompletedTask;
    }

    protected override ValueTask OnShutdown(IEventActorContext<FuturesBarDataEventActor> context)
        => _eventParameters.FuturesBarDataTimer.StopAllAsync();



    /// <summary>
    /// Parses an incoming NATS message and resolves it to a corresponding event based on the message
    /// subject and verb.
    /// </summary>
    /// <param name="context">The actor context used for event processing. Cannot be null.</param>
    /// <param name="message">The NATS message containing the event data to parse. Cannot be null.</param>
    /// <returns>An event object representing the parsed event corresponding to the message and verb.</returns>
    /// <exception cref="InvalidOperationException">Thrown if the message subject does not correspond to a known event or if the event cannot be
    /// resolved from the message.</exception>
    protected override IEvent ParseMessage(IEventActorContext<FuturesBarDataEventActor> context, IActorMessage message)
        => ParseMappedEvent(context, message, _parseMap);

    /// <summary>
    /// Maps event verb strings to factory functions that convert NATS messages into corresponding event instances.
    /// </summary>
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, IEvent>> _parseMap = new Dictionary<string, Func<IActorMessage, IEvent>>(StringComparer.Ordinal)
    {
        [FuturesBarDataStreamingStartedEvent.Verb] = msg => msg.AsEvent<FuturesBarDataStreamingStartedEvent>()!,
        [FuturesBarDataStreamingStoppedEvent.Verb] = msg => msg.AsEvent<FuturesBarDataStreamingStoppedEvent>()!,
        [FuturesBarDataInsertedEvent.Verb] = msg => msg.AsEvent<FuturesBarDataInsertedEvent>()!,
        [FuturesBarDataDeletedEvent.Verb] = msg => msg.AsEvent<FuturesBarDataDeletedEvent>()!
    };

    /// <summary>
    /// Asynchronously processes an event received by the event actor using the appropriate event handler.
    /// </summary>
    /// <param name="context">The context in which the event actor is executing. Provides access to actor state and services required
    /// for event handling. Cannot be null.</param>
    /// <param name="event">The event to be processed by the event actor. Cannot be null.</param>
    /// <returns>A task that represents the asynchronous receive operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown if no handler is registered for the event type, or if the event cannot be resolved from the message.</exception>
    protected override async ValueTask ReceiveAsync(IEventActorContext<FuturesBarDataEventActor> context, IEvent @event)
    {
        IsArgumentNull.Check(context);
        IsArgumentNull.Check(@event);
        var receiveFunc = ResolveMappedEventHandler(@event, _receiveMap);
        _ = await (receiveFunc.Invoke(@event, EventContext, EventContext, EventContext, _eventParameters, _logger)).ConfigureAwait(false);
    }
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "This actor/service boundary records the exception and contains the failure according to its existing lifecycle or message contract.")] 
    /// <summary>
    /// Handles an exception that occurs during event actor processing and returns a failed service result containing
    /// error details.
    /// </summary>
    /// <param name="context">The event actor context in which the exception occurred. Provides access to actor state and metadata relevant to
    /// error handling.</param>
    /// <param name="threadId">The identifier of the actor thread where the exception was raised. Used to associate the error with the correct
    /// execution context.</param>
    /// <param name="event">The event being processed when the exception was thrown.</param>
    /// <param name="ex">The exception that was thrown during actor processing. Contains information about the error to be reported.</param>
    /// <returns>A task that represents the asynchronous exception handling operation.</returns>
    protected override async ValueTask OnExceptionAsync(IEventActorContext<FuturesBarDataEventActor> context, ActorThreadId threadId, IEvent @event, Exception ex)
    {
        IsArgumentNull.Check(context);
        IsArgumentNull.Check(threadId);
        IsArgumentNull.Check(@event);
        try
        {
            await (ex.SendErrorEventAsync<global::TomasAI.IFM.Shared.EventModelActor.Events.EventExceptionEvent, ActorEntityId>(ErrorType.EventService, context)).ConfigureAwait(false);
        }
        catch (Exception innerEx)
        {
            await (innerEx.SendErrorEventAsync<global::TomasAI.IFM.Shared.EventModelActor.Events.EventExceptionEvent, ActorEntityId>(ErrorType.EventService, context)).ConfigureAwait(false);
            global::TomasAI.IFM.Domain.MarketData.Feed.ActorLifecycleDiagnosticLog.Write19(_logger, innerEx, Actor);
        }
    }
}
