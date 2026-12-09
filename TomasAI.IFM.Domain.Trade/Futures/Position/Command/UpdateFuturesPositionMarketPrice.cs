using TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Command;

public static class UpdateFuturesPositionMarketPrice
{

    /// <param name="command">
    /// The command containing the leg, price, sequence, time, and route generation.
    /// </param>
    extension(UpdateFuturesPositionMarketPriceCommand command)
    {
        /// <summary>
        /// Applies a newer market price to one leg of an open futures position.
        /// </summary>
        ///
        /// <param name = "state">The resident event-sourced futures-position state.</param>
        /// <returns>A successful result with a pending state-change event, or the rejected transition.</returns>
        public ServiceResult<GuidResult> Execute(FuturesPositionCommandState state)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(state);
            var errorMsg = "FuturesPosition.STATE.APPLY_FAILED: unable to apply UpdateFuturesPositionMarketPrice event";
            var updated = command.Compute(state, out var positionChange) switch
            {
                _ when !positionChange.Accepted => command.UpdateFailed(ref errorMsg, $"{positionChange.RejectionCode};{positionChange.RejectionReason}"),
                _ when positionChange.PositionSnapshot is null => command.UpdateFailed(ref errorMsg, "FuturesPosition: the computed position snapshot is missing."),
                _ => PositionMarketUpdate.Apply(positionChange, command.CreateFuturesPositionChangedEvent,
                    source => state.Update(source, command),
                    static (source, seal) => source with { Id = Guid.NewGuid(), PositionSnapshot = seal })
            };
            return updated ? new ServiceOk<GuidResult>(new GuidResult(command.CommandId)) : command.UpdateFailed(errorMsg);
        }
    }

    /// <summary>Rehydrates the position calculation model from the current aggregate state.</summary>
    /// <param name = "state">The resident event-sourced futures-position state.</param>
    /// <returns>A calculation model ready to evaluate the price update.</returns>
    static StrategyPositionActorStateMachine CreateStateMachine(FuturesPositionCommandState state)
    {
        var stateMachine = new StrategyPositionActorStateMachine();
        if (state.PositionSnapshot is { } current)
            stateMachine.Replay(current);
        return stateMachine;
    }

    /// <param name="command">
    /// The originating price-update command.
    /// The concrete position intent.
    /// </param>
    extension(UpdateFuturesPositionMarketPriceCommand command)
    {
        /// <summary>Creates the private event containing the accepted position snapshot.</summary>
        ///
        /// <param name = "snapshot">The accepted position snapshot.</param>
        /// <returns>The private futures-position state-change event.</returns>
        FuturesPositionChangedEvent CreateFuturesPositionChangedEvent(StrategyPositionSnapshot snapshot) => new()
        {
            Id = Model.FuturesPositionSourceIdentity.Create(command, snapshot),
            CommandId = command.CommandId,
            Subject = new(ActorType.Event, "FuturesTradePositionEvent", FuturesPositionChangedEvent.Verb, command.EntityId.Format()),

            EntityId = command.EntityId,
            PositionSnapshot = snapshot
        };

        /// <summary>Computes a position change in an isolated calculation workspace.</summary>
        ///
        /// <param name = "state">The authoritative position state, read without mutation.</param>
        /// <param name = "positionChange">The proposed position snapshot or business rejection.</param>
        /// <returns>True when the position change is accepted.</returns>
        internal bool Compute(FuturesPositionCommandState state, out PositionChange positionChange)
        {
            var stateMachine = CreateStateMachine(state);
            positionChange = PositionMarketUpdate.Compute(stateMachine, command.EffectiveAtUtc, machine => machine.UpdateLeg(command.TradeLegId, command.Price, command.SourceSequence, command.EffectiveAtUtc, command.RouteGeneration));
            return positionChange.Accepted;
        }
    }
}
