using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Command;

public static class AdvanceEsDailyPositionMonitoring
{
    extension(AdvanceEsDailyPositionMonitoringCommand command)
    {
        public async Task<ServiceResult<GuidResult>> ExecuteAsync(FuturesPositionCommandState state,
            IEventSourceActorDbContext source, EsDailySourceReadStore sessions, CancellationToken token)
        {
            var position = state.PositionSnapshot ?? throw new InvalidOperationException("ES_DAILY.POSITION_NOT_FOUND");
            if (!position.IsOpen) return new ServiceOk<GuidResult>(new(command.CommandId));
            if (position.DailyFuturesEntry?.EsDaily is not { } evidence || !EsDailyMonitoring.MatchesPosition(position))
                throw new InvalidOperationException("ES_DAILY.POSITION_MONITOR_OWNER_MISMATCH");
            var row = await source.GetEventLogByEventIdAsync(command.SourceEventLogId, token).ConfigureAwait(false);
            if (row?.ToDomainEvent() is not EsDailyFramesObservedEvent batch || row.StreamVersion != command.SourceStreamVersion
                || batch.Id != command.SourceEventId || batch.EntityId != evidence.SessionId || batch.SourceEpoch != evidence.SourceEpoch
                || (await source.GetEventStreamIdFromDbAsync(evidence.SessionId.CommandStream).ConfigureAwait(false))?.EventStreamId != row.EventStreamId)
                throw new InvalidOperationException("ES_DAILY.POSITION_SOURCE_RECEIPT_MISMATCH");
            var through = batch.Frames[^1].Ordinal;
            var monitor = position.EsDailyMonitoring!;
            if (through <= monitor.LastOrdinal) return new ServiceOk<GuidResult>(new(command.CommandId));
            var journal = await sessions.ExitFramesAsync(evidence.SessionId, evidence.SourceEpoch, token).ConfigureAwait(false);
            foreach (var frame in journal.Where(value => value.Ordinal > monitor.LastOrdinal && value.Ordinal <= through))
                monitor = EsDailyMonitoring.Observe(monitor, EsDailyOpeningMonitorHandoff.Frame(evidence, frame));
            if (monitor.LastOrdinal != through) throw new InvalidOperationException("ES_DAILY.POSITION_SOURCE_JOURNAL_INCOMPLETE");
            var calculation = new TomasAI.IFM.Domain.Trade.Futures.Position.Model.StrategyPositionActorStateMachine();
            calculation.Replay(position);
            var marked = calculation.UpdateEsDailyJournal(monitor);
            if (!marked.Accepted) throw new InvalidOperationException(marked.Code);
            var next = marked.Value!;
            var fact = new FuturesPositionChangedEvent
            {
                Id = Guid.NewGuid(), CommandId = command.CommandId, EntityId = command.EntityId, PositionSnapshot = next,
                Subject = new(ActorType.Event, "FuturesTradePositionEvent", FuturesPositionChangedEvent.Verb, command.EntityId.Format())
            };
            if (!state.Update(fact, command)) throw new InvalidOperationException("ES_DAILY.POSITION_MONITOR_APPLY_FAILED");
            return new ServiceOk<GuidResult>(new(command.CommandId));
        }
    }
}
