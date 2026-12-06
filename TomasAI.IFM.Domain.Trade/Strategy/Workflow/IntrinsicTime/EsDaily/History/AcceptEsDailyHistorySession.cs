using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Pure command transition. Source receipt verification belongs to actor admission, before this calculation.</summary>
public static class AcceptEsDailyHistorySession
{
    extension(AcceptEsDailyHistorySessionCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyHistoryCommandState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            var current = state.Definition;
            var requestHash = Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((command.EntityId, command.ExpectedRevision, command.Session))));
            var previous = current?.Operations.SingleOrDefault(x => x.CommandId == command.CommandId);
            if (previous is not null)
            {
                if (previous.RequestHash != requestHash) throw new InvalidOperationException("ES_DAILY.HISTORY_CONFLICTING_DUPLICATE");
                return new ServiceOk<GuidResult>(new(command.CommandId));
            }
            Validate(command);
            if ((current?.Revision ?? 0) != command.ExpectedRevision || current is not null && current.Id != command.EntityId)
                throw new InvalidOperationException("ES_DAILY.HISTORY_REVISION_CONFLICT");
            if (current?.Sessions.Any(x => x.Date == command.Session.Date) == true)
                throw new InvalidOperationException("ES_DAILY.HISTORY_SESSION_ALREADY_COMMITTED");
            var sessions = (current?.Sessions ?? []).Append(command.Session).OrderBy(x => x.Date).ToArray();
            // Guard needs six complete prior months plus the current month's observations.
            var latest = sessions[^1].Date;
            var minimum = new DateOnly(latest.Year, latest.Month, 1).AddMonths(-6);
            sessions = sessions.Where(x => x.Date >= minimum).ToArray();
            var next = new EsDailyHistoryDefinition(command.EntityId, (current?.Revision ?? 0) + 1,
                EsDailyHistoryCommandState.Copy(sessions), (current?.Operations ?? []).Append(new(command.CommandId, requestHash)).ToArray())
            { Calibrations = current?.Calibrations ?? [] };
            var fact = new EsDailyHistoryStateSnapshottedEvent
            {
                Id = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-history", command.EntityId.Format(), command.CommandId.ToString("N")), CommandId = command.CommandId, EntityId = command.EntityId,
                Subject = new(ActorType.Event, EsDailyHistoryStateSnapshottedEvent.Actor, EsDailyHistoryStateSnapshottedEvent.Verb, command.EntityId.Format()),
                Definition = next
            };
            return state.Update(fact, command) ? new ServiceOk<GuidResult>(new(command.CommandId))
                : new ServiceFailed<GuidResult>(command.ErrorCode, "ES_DAILY.HISTORY_APPLY_FAILED");
        }
    }

    public static string ContentHash(EsDailyHistoryEntityId id, EsDailyHistorySession session)
        => Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((id, session))));

    static void Validate(AcceptEsDailyHistorySessionCommand c)
    {
        var s = c.Session;
        if (c.CommandId == Guid.Empty || !c.EntityId.IsValid || c.Subject.EntityId != c.EntityId.Format()
            || s is null || s.Date.Year < 1971 || string.IsNullOrWhiteSpace(s.Contract) || s.Root != "ES"
            || s.Horizon != MarketData.Analytics.Shared.TimeFrameType.Daily || s.DetectorPolicy != "ES.ITI.OriginalAsymmetric.v1"
            || s.SourceLineage != c.EntityId.SourceLineage || string.IsNullOrWhiteSpace(s.EligibilityReason)
            || s.SourceResolution is not ("RawTrades.v1" or "CompletedSecondBars.v1")
            || c.EntityId.SourceLineage == "CompletedSecondBars.v1" && s.SourceResolution != "CompletedSecondBars.v1"
            || s.CompletionEventId == Guid.Empty || s.CompletionEventLogId <= 0 || s.CompletionStreamVersion <= 0 || s.SourceOrdinal <= 0 || s.CompletedThroughNs <= 0
            || s.Waves is null || s.MorningRows is null)
            throw new ArgumentException("ES_DAILY.HISTORY_EVIDENCE_INVALID");
        foreach (var wave in s.Waves)
            if (!Enum.IsDefined(wave.Clock) || wave.Direction is not (-1 or 1) || wave.DcNs <= 0
                || wave.EndNs < wave.DcNs || wave.EndNs > s.CompletedThroughNs || wave.ReachedExtension && !wave.Resolved)
                throw new ArgumentException("ES_DAILY.HISTORY_WAVE_INVALID");
        foreach (var row in s.MorningRows)
            if (row.DcNs <= 0 || row.DcNs > s.CompletedThroughNs || row.AtrRatio <= 0
                || new[] { row.AtrRatio, row.ReversalEfficiency, row.VwapDistanceT, row.RthReturnT }.Any(x => !double.IsFinite(x))
                || row.First15DownsideT is { } downside && (!double.IsFinite(downside) || downside < 0))
                throw new ArgumentException("ES_DAILY.HISTORY_GUARD_ROW_INVALID");
    }
}
