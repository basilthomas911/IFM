using TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Command.Model;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Command.State;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Command;

public static class EndOfDayIronCondorPosition
{

    /// <param name="command">
    /// The concrete position intent.
    /// The originating command.
    /// </param>
    extension(EndOfDayIronCondorPositionCommand command)
    {
        /// <summary>Computes and applies one accepted position change.</summary>
        ///
        /// <param name = "state">The authoritative position state.</param>
        /// <returns>The command acceptance or business failure.</returns>
        public ServiceResult<GuidResult> Execute(IronCondorPositionCommandState state)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(state);
            var errorMsg = "IronCondorPosition.STATE.APPLY_FAILED: unable to apply EndOfDayIronCondorPosition event";
            var updated = command.Compute(state, out var positionChange) switch
            {
                _ when !positionChange.Accepted => command.UpdateFailed(ref errorMsg, $"{positionChange.RejectionCode};{positionChange.RejectionReason}"),
                _ when positionChange.PositionSnapshot is null => command.UpdateFailed(ref errorMsg, "IronCondorPosition: the computed position snapshot is missing."),
                _ => state.Update(command.CreateIronCondorPositionChangedEvent(positionChange.PositionSnapshot, positionChange.RecoveredEndOfDay), command)
            };
            return updated ? new ServiceOk<GuidResult>(new GuidResult(command.CommandId)) : command.UpdateFailed(errorMsg);
        }

        /// <summary>Computes the position transition in an isolated calculation workspace.</summary>
        ///
        /// <param name = "state">The current position snapshot owner.</param>
        /// <param name = "positionChange">The proposed position snapshot or rejection.</param>
        /// <returns>True when the transition is accepted.</returns>
        internal bool Compute(IronCondorPositionCommandState state, out PositionChange positionChange)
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
            if (command.HistoricalSnapshot is { } historical) {
                try {
                    if (command.HistoricalSourceEventId <= 0 || state.PositionSnapshot is not { } current)
                        throw new InvalidOperationException("POSITION.HISTORY.INVALID_SOURCE;Committed source and current state are required.");
                    _ = HistoricalPositionEndOfDay.Seal(historical,current,command.ValueDate,command.EffectiveAtUtc);
                    positionChange = new(true,current,null,null);
                    return true;
                } catch (InvalidOperationException error) {
                    positionChange = new(false,null,"POSITION.HISTORY.INVALID_SOURCE",error.Message);
                    return false;
                }
            }
            var positionDecision = IronCondorPositionTransition.Compute(state.PositionSnapshot, machine => command.ValueDate == default ? machine.EndOfDay(command.EffectiveAtUtc) : machine.EndOfDay(command.ValueDate, command.EffectiveAtUtc));
            positionChange = new(positionDecision.Accepted, positionDecision.Value, positionDecision.Code, positionDecision.Detail);
            return positionChange.Accepted;
        }

        /// <summary>Creates the source event with the originating command ID.</summary>
        ///
        /// <param name = "positionSnapshot">The accepted position snapshot.</param>
        /// <returns>The event ready for state application.</returns>
        internal IronCondorPositionChangedEvent CreateIronCondorPositionChangedEvent(StrategyPositionSnapshot positionSnapshot, StrategyPositionSnapshot? recovered = null) => new()
        {
            Id = global::TomasAI.IFM.Domain.Trade.Futures.Option.Position.Model.OptionPositionSourceIdentity.Create(command, positionSnapshot),
            CommandId = command.CommandId,
            Subject = new(ActorType.Event, "FuturesIronCondorTradePositionEvent", IronCondorPositionChangedEvent.Verb, command.EntityId.Format()),

            EntityId = command.EntityId,
            PositionSnapshot = positionSnapshot,
            HistoricalEndOfDay = recovered ?? (command.HistoricalSnapshot is { } mark
                ? HistoricalPositionEndOfDay.Seal(mark,positionSnapshot,command.ValueDate,command.EffectiveAtUtc) : null),
            HistoricalSourceEventId = command.HistoricalSourceEventId
        };
    }
}
