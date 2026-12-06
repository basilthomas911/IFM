using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Calculates immutable monthly quantiles from a captured roster of committed session receipts.</summary>
public static class CalculateEsDailyGuard
{
    extension(CalculateEsDailyGuardCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyHistoryCommandState state)
        {
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.GUARD_HISTORY_MISSING");
            var requestHash = Hash((command.EntityId, command.ExpectedRevision, command.ForecastMonth, command.ExpectedSessions));
            var previous = current.Operations.SingleOrDefault(operation => operation.CommandId == command.CommandId);
            if (previous is not null)
            {
                if (previous.RequestHash != requestHash) throw new InvalidOperationException("ES_DAILY.HISTORY_CONFLICTING_DUPLICATE");
                return new ServiceOk<GuidResult>(new(command.CommandId));
            }
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.Subject.EntityId != current.Id.Format()
                || command.ExpectedRevision != current.Revision)
                throw new ArgumentException("ES_DAILY.GUARD_COMMAND_INVALID");
            var cutoffs = EsDailyHistoryCalculations.Guard(current, command.ForecastMonth, command.ExpectedSessions);
            var sessions = command.ExpectedSessions.Select(date => current.Sessions.Single(session => session.Date == date)).ToArray();
            var rows = sessions.Where(session => session.Eligible).SelectMany(session => session.MorningRows).ToArray();
            var id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-guard", current.Id.Format(), command.CommandId.ToString("N"));
            var fence = Hash((current.Id, command.ForecastMonth, sessions.Select(session => new
            {
                session.Date, session.CompletionEventId, session.CompletionEventLogId, session.CompletionStreamVersion,
                session.SourceOrdinal, session.CompletedThroughNs, Hash = AcceptEsDailyHistorySession.ContentHash(current.Id, session)
            }).Select(value => (value.Date, value.CompletionEventId, value.CompletionEventLogId, value.CompletionStreamVersion,
                value.SourceOrdinal, value.CompletedThroughNs, value.Hash)).ToArray()));
            var guard = new EsDailyGuardSnapshot
            {
                ForecastMonth = command.ForecastMonth, CalculationEventId = id, CalculationCommandId = command.CommandId, HistoryFenceHash = fence,
                HistoryStart = command.ForecastMonth.AddMonths(-6), HistoryWaves = rows.Length,
                Signal15Samples = rows.Count(row => row.First15DownsideT.HasValue), MaximumEvidenceNs = sessions.Max(session => session.CompletedThroughNs),
                AtrQ40 = cutoffs.AtrQ40, EfficiencyQ40 = cutoffs.EfficiencyQ40, VwapQ80 = cutoffs.VwapQ80,
                RthReturnQ80 = cutoffs.RthReturnQ80, DownsideQ60 = cutoffs.DownsideQ60
            };
            var forecastNs = (command.ForecastMonth.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).Ticks - DateTime.UnixEpoch.Ticks) * 100;
            if (guard.MaximumEvidenceNs >= forecastNs) throw new InvalidOperationException("ES_DAILY.GUARD_FUTURE_EVIDENCE");
            var calculation = new EsDailyGuardCalibration(id, current.Revision, command.ExpectedSessions.ToArray(), guard);
            var next = current with { Revision = current.Revision + 1,
                Operations = current.Operations.Append(new(command.CommandId, requestHash)).ToArray(),
                Calibrations = current.Calibrations.Append(calculation).ToArray() };
            state.Update(new EsDailyHistoryStateSnapshottedEvent
            {
                Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-guard-snapshot", current.Id.Format(), command.CommandId.ToString("N")),
                CommandId = command.CommandId, EntityId = current.Id, Definition = next,
                Subject = new(ActorType.Event, EsDailyHistoryStateSnapshottedEvent.Actor, EsDailyHistoryStateSnapshottedEvent.Verb, current.Id.Format())
            }, command);
            state.Update(new EsDailyGuardCalibratedEvent
            {
                Id = id, CommandId = command.CommandId, EntityId = current.Id, Calibration = calculation,
                Subject = new(ActorType.Event, EsDailyGuardCalibratedEvent.Actor, EsDailyGuardCalibratedEvent.Verb, current.Id.Format())
            }, command);
            return new ServiceOk<GuidResult>(new(command.CommandId));
        }
    }
    static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(value)));
}
