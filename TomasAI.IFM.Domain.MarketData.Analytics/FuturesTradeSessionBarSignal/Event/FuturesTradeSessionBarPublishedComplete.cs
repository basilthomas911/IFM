using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Event;

/// <summary>Publishes the consumer realtime event only after successful ScyllaDB projection.</summary>
public static class FuturesTradeSessionBarPublishedComplete
{

    extension(FuturesTradeSessionBarPublishedCompleteEvent @event)
    {
        /// <summary>Forwards one persisted bar to all realtime bar-derived consumers.</summary>
        public async ValueTask<bool> ExecuteAsync(
            IFuturesTradeSessionBarSignalEventContext context,
            ILogger<FuturesTradeSessionBarSignalEventActor> logger)
        {
            ArgumentNullException.ThrowIfNull(@event);
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(logger);
            var realtime = new FuturesTradeSessionBarClosedRealtimeEvent
            {
                Subject = new(
                    ActorType.Realtime,
                    FuturesTradeSessionBarClosedRealtimeEvent.Actor,
                    FuturesTradeSessionBarClosedRealtimeEvent.Verb,
                    @event.EntityId.Format()),
                Id = @event.Bar.ObservationId.Value,
                EntityId = @event.EntityId,
                CommandId = @event.CommandId,
                AggregateId = @event.EntityId.Format(),
                EventSource = nameof(FuturesTradeSessionBarSignalEventActor),
                ReceivedOn = @event.ReceivedOn,
                Observation = @event.Bar
            };
            // Closed is a new derived publication, not the terminal event's wire
            // retry. Reusing its ReplayMessageId aliases two subjects/payloads.
            // Derive a stable identity from the immutable parent only: changed
            // retry bodies must still fail the normal wire-identity guard.
            var forwarded = MessageOrigins.DerivePublication(@event, realtime,
                "FuturesTradeSessionBar.PersistedToClosed.v1");
            // This bar bridge historically treats an unassociated persisted
            // body as explicitly unknown, rather than a fresh message clock.
            if (MessageOrigins.Get(@event) is null) MessageOrigins.Restore(forwarded, null);
            await context.SendAsync<FuturesTradeSessionBarClosedRealtimeEvent,
                FuturesTradeSessionBarEntityId>(forwarded).ConfigureAwait(false);
            FuturesTradeSessionBarPublicationProgress.Record(@event.Bar);
            return true;
        }
    }

}
