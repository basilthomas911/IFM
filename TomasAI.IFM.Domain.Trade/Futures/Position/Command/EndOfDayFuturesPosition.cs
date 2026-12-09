using TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Command;

public static class EndOfDayFuturesPosition
{

    /// <param name="command">
    /// The command containing the end-of-day UTC time.
    /// </param>
    extension(EndOfDayFuturesPositionCommand command)
    {
        /// <summary>
        /// Records an end-of-day snapshot for an open futures position.
        /// </summary>
        ///
        /// <param name = "state">The event-sourced futures-position state.</param>
        /// <returns>A successful result with a pending state-change event, or the rejected transition.</returns>
        public ServiceResult<GuidResult> Execute(FuturesPositionCommandState state)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(state);
            var errorMsg = "FuturesPosition.STATE.APPLY_FAILED: unable to apply EndOfDayFuturesPosition event";
            var updated = command.Compute(state, out var positionChange) switch
            {
                _ when !positionChange.Accepted => command.UpdateFailed(ref errorMsg, $"{positionChange.RejectionCode};{positionChange.RejectionReason}"),
                _ when positionChange.PositionSnapshot is null => command.UpdateFailed(ref errorMsg, "FuturesPosition: the computed position snapshot is missing."),
                _ => state.Update(command.CreateFuturesPositionChangedEvent(positionChange.PositionSnapshot, positionChange.RecoveredEndOfDay), command)
            };
            return updated ? new ServiceOk<GuidResult>(new GuidResult(command.CommandId)) : command.UpdateFailed(errorMsg);
        }
    }

    /// <summary>Rehydrates the position calculation model from the current aggregate state.</summary>
    /// <param name = "state">The event-sourced futures-position state.</param>
    /// <returns>A calculation model ready to evaluate the end-of-day transition.</returns>
    static StrategyPositionActorStateMachine CreateStateMachine(FuturesPositionCommandState state)
    {
        var stateMachine = new StrategyPositionActorStateMachine();
        if (state.PositionSnapshot is { } current)
            stateMachine.Replay(current);
        return stateMachine;
    }

    /// <param name="command">
    /// The originating end-of-day command.
    /// The concrete position intent.
    /// </param>
    extension(EndOfDayFuturesPositionCommand command)
    {
        /// <summary>Creates the private event containing the accepted position snapshot.</summary>
        ///
        /// <param name = "snapshot">The accepted position snapshot.</param>
        /// <returns>The private futures-position state-change event.</returns>
        FuturesPositionChangedEvent CreateFuturesPositionChangedEvent(StrategyPositionSnapshot snapshot, StrategyPositionSnapshot? recovered = null) => new()
        {
            Id = Model.FuturesPositionSourceIdentity.Create(command, snapshot),
            CommandId = command.CommandId,
            Subject = new(ActorType.Event, "FuturesTradePositionEvent", FuturesPositionChangedEvent.Verb, command.EntityId.Format()),

            EntityId = command.EntityId,
            PositionSnapshot = snapshot, HistoricalEndOfDay = recovered, HistoricalSourceEventId = command.HistoricalSourceEventId
        };

        /// <summary>Computes a position change in an isolated calculation workspace.</summary>
        ///
        /// <param name = "state">The authoritative position state, read without mutation.</param>
        /// <param name = "positionChange">The proposed position snapshot or business rejection.</param>
        /// <returns>True when the position change is accepted.</returns>
        internal bool Compute(FuturesPositionCommandState state, out PositionChange positionChange)
        {
            if (command.HistoricalClosingQuotes is { Length: > 0 })
            {
                try
                {
                    if (command.HistoricalSourceEventId <= 0 || command.HistoricalSnapshot is not { } source || state.PositionSnapshot is not { } current)
                        throw new InvalidOperationException("POSITION.EOD_RECOVERY.INVALID_SOURCE");
                    var recovered = StoredQuotePositionEndOfDayRecovery.Recover(source, current, command.ValueDate, command.EffectiveAtUtc, command.HistoricalClosingQuotes, command.PreviousEndOfDay);
                    positionChange = new(true, recovered.Current, null, null) { RecoveredEndOfDay = recovered.Seal };
                    return true;
                }
                catch (InvalidOperationException error)
                {
                    positionChange = new(false, null, "POSITION.EOD_RECOVERY.REJECTED", error.Message);
                    return false;
                }
            }
            var stateMachine = CreateStateMachine(state);
            var positionDecision = command.ValueDate == default ? stateMachine.EndOfDay(command.EffectiveAtUtc) : stateMachine.EndOfDay(command.ValueDate, command.EffectiveAtUtc);
            positionChange = new(positionDecision.Accepted, positionDecision.Value, positionDecision.Code, positionDecision.Detail);
            return positionChange.Accepted;
        }
    }
}
