using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Model;
internal static class PositionProjectionActions
{
    /// <summary>Rebuilds position history and current routing without publishing market marks or lifecycle commands.</summary>
    public static async Task RebuildReadModelAsync(IDbContextFactory dbFactory, PositionChangedEvent changed)
    {
        await WritePositionAsync(dbFactory, changed.State).ConfigureAwait(false);
        if (changed.State.Phase is StrategyPositionPhase.Open or StrategyPositionPhase.Close or StrategyPositionPhase.Correction)
            await WriteRoutesAsync(dbFactory, changed.State).ConfigureAwait(false);
    }

    public static async Task ProjectAsync(ICommandActorContext context, IDbContextFactory dbFactory, PositionChangedEvent changed, string positionActor, string realtimeActor, string tradePlanRealtimeActor, bool deferCloseCleanup = false)
    {
        changed = PositionPublicationIdentity.ForProjection(changed);
        if (!string.Equals(dbFactory.TradeDb.ProviderName, "System.Data.Postgres", StringComparison.Ordinal))
            await WritePositionAsync(dbFactory, changed.State).ConfigureAwait(false);
        await PublishTradePlanUpdateAsync(context, changed, tradePlanRealtimeActor).ConfigureAwait(false);
        if (changed.State.Phase is StrategyPositionPhase.Open or StrategyPositionPhase.Close or StrategyPositionPhase.Correction)
        {
            if (!string.Equals(dbFactory.TradeDb.ProviderName, "System.Data.Postgres", StringComparison.Ordinal))
                await WriteRoutesAsync(dbFactory, changed.State).ConfigureAwait(false);
            // Iron-condor close cleanup is ordered after the durable final plan by its close coordinator.
            if (!deferCloseCleanup)
                await context.SendAsync<OpenPositionRoutesChangedEvent, StrategyPositionId>(new OpenPositionRoutesChangedEvent { Subject = new ActorSubject(ActorType.Realtime, realtimeActor, OpenPositionRoutesChangedEvent.Verb, changed.EntityId.Format()), EntityId = changed.EntityId, Id = changed.Id, EventId = changed.EventId, CommandId = changed.CommandId, AggregateId = changed.AggregateId, EventSource = changed.EventSource, ReceivedOn = changed.ReceivedOn, Position = changed.State }).ConfigureAwait(false);
        }

        switch (changed.State.Phase)
        {
            case StrategyPositionPhase.Open:
                await context.SendAsync<StrategyPositionOpenedEvent, StrategyPositionId>(CreateBoundary<StrategyPositionOpenedEvent>(changed, "StrategyPositionOpened")).ConfigureAwait(false);
                break;
            case StrategyPositionPhase.Close:
                await context.SendAsync<StrategyPositionClosedEvent, StrategyPositionId>(CreateBoundary<StrategyPositionClosedEvent>(changed, "StrategyPositionClosed")).ConfigureAwait(false);
                break;
            case StrategyPositionPhase.Correction:
                await context.SendAsync<StrategyPositionCorrectedEvent, StrategyPositionId>(CreateBoundary<StrategyPositionCorrectedEvent>(changed, "StrategyPositionCorrected")).ConfigureAwait(false);
                break;
        }
    }

    internal static Task WritePositionAsync(IDbContextFactory databases, StrategyPositionSnapshot position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (!position.Id.IsValid)
            throw new ArgumentException("Valid position identity is required.", nameof(position));
        return databases.TradeDb.UpsertStrategyPositionAsync(position);
    }

    static Task WriteRoutesAsync(IDbContextFactory databases, StrategyPositionSnapshot position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (position.Legs.Any(static leg => string.IsNullOrWhiteSpace(leg.ContractId)))
            throw new ArgumentException("Every routed position leg requires ContractId.", nameof(position));
        return databases.TradeDb.ReplaceOpenPositionRoutesAsync(position);
    }

    static ValueTask PublishTradePlanUpdateAsync(ICommandActorContext context, PositionChangedEvent changed, string realtimeActor)
    {
        var subject = new ActorSubject(ActorType.Realtime, realtimeActor, PositionChangedEvent.Verb, changed.EntityId.Format());
        return changed switch
        {
            Shared.Futures.Option.Position.IronCondorPositionChangedEvent ironCondor => context.SendAsync<Shared.Futures.Option.Position.IronCondorPositionChangedEvent, StrategyPositionId>(global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.DerivePublication(ironCondor, ironCondor with { Subject = subject }, "Position.ChangedRealtime.v1")),
            Shared.Futures.Option.Position.VerticalSpreadPositionChangedEvent verticalSpread => context.SendAsync<Shared.Futures.Option.Position.VerticalSpreadPositionChangedEvent, StrategyPositionId>(global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.DerivePublication(verticalSpread, verticalSpread with { Subject = subject }, "Position.ChangedRealtime.v1")),
            Shared.Futures.Position.FuturesPositionChangedEvent futures => context.SendAsync<Shared.Futures.Position.FuturesPositionChangedEvent, StrategyPositionId>(global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.DerivePublication(futures, futures with { Subject = subject }, "Position.ChangedRealtime.v1")),
            _ => throw new InvalidOperationException($"Unsupported position event {changed.GetType().Name}.")};
    }

    static TBoundary CreateBoundary<TBoundary>(PositionChangedEvent changed, string verb)
        where TBoundary : PositionBoundaryEvent, new() => new()
    {
        Subject = new ActorSubject(ActorType.Notify, PositionBoundaryEvent.Actor, verb, changed.EntityId.Format()),
        EntityId = changed.EntityId,
        Id = changed.Id,
        EventId = changed.EventId,
        CommandId = changed.CommandId,
        AggregateId = changed.AggregateId,
        EventSource = changed.EventSource,
        ReceivedOn = changed.ReceivedOn,
        Position = changed.State
    };
}
