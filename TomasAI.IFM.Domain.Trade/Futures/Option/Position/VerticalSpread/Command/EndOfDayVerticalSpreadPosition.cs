using TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Command.Model;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Command.State;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Command;

public static class EndOfDayVerticalSpreadPosition
{

    /// <param name="command">
    /// The concrete position intent.
    /// The originating command.
    /// </param>
    extension(EndOfDayVerticalSpreadPositionCommand command)
    {
        /// <summary>Computes and applies one accepted position change.</summary>
        ///
        /// <param name = "state">The authoritative position state.</param>
        /// <returns>The command acceptance or business failure.</returns>
        public ServiceResult<GuidResult> Execute(VerticalSpreadPositionCommandState state)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(state);
            var errorMsg = "VerticalSpreadPosition.STATE.APPLY_FAILED: unable to apply EndOfDayVerticalSpreadPosition event";
            var updated = command.Compute(state, out var positionChange) switch
            {
                _ when !positionChange.Accepted => command.UpdateFailed(ref errorMsg, $"{positionChange.RejectionCode};{positionChange.RejectionReason}"),
                _ when positionChange.PositionSnapshot is null => command.UpdateFailed(ref errorMsg, "VerticalSpreadPosition: the computed position snapshot is missing."),
                _ => state.Update(command.CreateVerticalSpreadPositionChangedEvent(positionChange.PositionSnapshot, positionChange.RecoveredEndOfDay), command)
            };
            return updated ? new ServiceOk<GuidResult>(new GuidResult(command.CommandId)) : command.UpdateFailed(errorMsg);
        }

        /// <summary>Computes the position transition in an isolated calculation workspace.</summary>
        ///
        /// <param name = "state">The current position snapshot owner.</param>
        /// <param name = "positionChange">The proposed position snapshot or rejection.</param>
        /// <returns>True when the transition is accepted.</returns>
        internal bool Compute(VerticalSpreadPositionCommandState state, out PositionChange positionChange)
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
            var positionDecision = VerticalSpreadPositionTransition.Compute(state.PositionSnapshot, machine => command.ValueDate == default ? machine.EndOfDay(command.EffectiveAtUtc) : machine.EndOfDay(command.ValueDate, command.EffectiveAtUtc));
            positionChange = new(positionDecision.Accepted, positionDecision.Value, positionDecision.Code, positionDecision.Detail);
            return positionChange.Accepted;
        }

        /// <summary>Creates the source event with the originating command ID.</summary>
        ///
        /// <param name = "positionSnapshot">The accepted position snapshot.</param>
        /// <returns>The event ready for state application.</returns>
        internal VerticalSpreadPositionChangedEvent CreateVerticalSpreadPositionChangedEvent(StrategyPositionSnapshot positionSnapshot, StrategyPositionSnapshot? recovered = null) => new()
        {
            Id = global::TomasAI.IFM.Domain.Trade.Futures.Option.Position.Model.OptionPositionSourceIdentity.Create(command, positionSnapshot),
            CommandId = command.CommandId,
            Subject = new(ActorType.Event, "FuturesVerticalSpreadTradePositionEvent", VerticalSpreadPositionChangedEvent.Verb, command.EntityId.Format()),

            EntityId = command.EntityId,
            PositionSnapshot = positionSnapshot, HistoricalEndOfDay = recovered, HistoricalSourceEventId = command.HistoricalSourceEventId
        };
    }
}
