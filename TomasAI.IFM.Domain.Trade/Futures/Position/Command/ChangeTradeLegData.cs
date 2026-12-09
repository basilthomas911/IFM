using TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Command;

public static class ChangeTradeLegData
{

    /// <param name="command">
    /// The routed leg-data command.
    /// </param>
    extension(ChangeTradeLegDataCommand command)
    {
        /// <summary>
        /// Applies routed contract and market-price data to one futures-position leg.
        /// </summary>
        ///
        /// <param name = "state">The resident event-sourced futures-position state.</param>
        /// <returns>A successful result with a pending state-change event, or the rejected transition.</returns>
        public ServiceResult<GuidResult> Execute(FuturesPositionCommandState state)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(state);
            var errorMsg = "FuturesPosition.STATE.APPLY_FAILED: unable to apply ChangeTradeLegData event";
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
    /// <returns>A calculation model ready to evaluate the routed leg update.</returns>
    static StrategyPositionActorStateMachine CreateStateMachine(FuturesPositionCommandState state)
    {
        var stateMachine = new StrategyPositionActorStateMachine();
        if (state.PositionSnapshot is { } current)
            stateMachine.Replay(current);
        return stateMachine;
    }

    /// <param name="command">
    /// The originating routed leg-data command.
    /// The concrete position intent.
    /// </param>
    extension(ChangeTradeLegDataCommand command)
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
            positionChange = PositionMarketUpdate.Compute(stateMachine, command.EffectiveAtUtc, machine => machine.UpdateLeg(command.TradeLegId, command.ContractId, command.Price, command.SourceSequence, command.EffectiveAtUtc, command.RouteGeneration));
            return positionChange.Accepted;
        }
    }
}
