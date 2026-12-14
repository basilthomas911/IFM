using MessagePack;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Rejects caller-authored eligibility by checking the exact committed session decision and activation.</summary>
public sealed class EsDailyDecisionSourceVerifier(IEventSourceActorDbContext source)
{
    public async Task<bool> VerifyAsync(EsDailyEntryEvidence evidence, CancellationToken token = default)
    {
        if (evidence.DecisionEventLogId <= 0 || evidence.DecisionStreamVersion <= 0 || evidence.DecisionSourceEventId == Guid.Empty)
            return false;
        var row = await source.GetEventLogByEventIdAsync(evidence.DecisionEventLogId, token).ConfigureAwait(false);
        if (row?.ToDomainEvent() is not EsDailySessionStateSnapshottedEvent fact || row.StreamVersion != evidence.DecisionStreamVersion
            || fact.Id != evidence.DecisionSourceEventId || fact.EntityId != evidence.SessionId || fact.Definition.Activation.CaptureOnly
            || !fact.NewDecisionIds.Contains(evidence.Decision.Id)
            || fact.Definition.CapacityDecisionId != evidence.Decision.Id || !evidence.Decision.Accepted)
            return false;
        var stream = await source.GetEventStreamIdFromDbAsync(evidence.SessionId.CommandStream).ConfigureAwait(false);
        if (stream?.EventStreamId != row.EventStreamId) return false;
        var recorded = fact.Definition.Decisions.SingleOrDefault(value => value.Id == evidence.Decision.Id);
        var activation = fact.Definition.Activation;
        var windowEnd = EntryWindowEnd(activation, evidence.Decision);
        return recorded is not null && MessagePackSerializer.Serialize(recorded).SequenceEqual(MessagePackSerializer.Serialize(evidence.Decision))
            && activation.Portfolio == evidence.Portfolio && activation.AssignmentId == evidence.AssignmentId
            && activation.AssignmentRevision == evidence.AssignmentRevision && activation.SourceEpoch == evidence.SourceEpoch
            && activation.CalendarVersion == evidence.CalendarVersion && activation.FlattenUtc == evidence.FlattenAtUtc
            && windowEnd is not null && evidence.EntryWindowEndUtc == windowEnd
            && evidence.DetectorPolicy == "ES.ITI.OriginalAsymmetric.v1";
    }

    public async Task<bool> VerifyStartAsync(ExecuteIntrinsicTimeStrategyWorkflowCommand command, CancellationToken token = default)
    {
        if (command.EsDailyEntry is not { } evidence || !await VerifyAsync(evidence, token).ConfigureAwait(false)) return false;
        var row = await source.GetEventLogByEventIdAsync(evidence.DecisionEventLogId, token).ConfigureAwait(false);
        var activation = ((EsDailySessionStateSnapshottedEvent)row!.ToDomainEvent()!).Definition.Activation;
        var signal = command.TriggerEvent.FuturesItiSignal;
        var assignment = command.EntityId.Assignment;
        var at = DateTime.UnixEpoch.AddTicks(evidence.Decision.SignalNs / 100);
        return command.TriggerEventId == evidence.Decision.Id && command.TriggerEvent.Id == evidence.Decision.Id
            && command.FundId == activation.FundId && assignment is not null
            && assignment.FundId == activation.FundId && assignment.PortfolioId == activation.PortfolioId
            && command.EntityId.ItiSignalEntityId.TimePeriod == TimeFrameType.Daily
            && command.EntityId.ItiSignalEntityId.ContractId == evidence.SessionId.Contract
            && signal is not null && signal.ValueDate == evidence.SessionId.Date
            && signal.IntrinsicPrice == (double)evidence.Decision.SignalPrice
            && command.RequestedAtUtc >= at && command.RequestedAtUtc < evidence.EntryWindowEndUtc
            && command.TriggerEvent.CreatedOn == at;
    }

    public static DateTime? EntryWindowEnd(EsDailySessionActivation activation, string policy)
    {
        var minutes = policy switch
        {
            "ES.Daily.MorningBull.GuardedEntry.v1" or "ES.Daily.MorningBear.ATR10.Drawdown2000.v1" => 90,
            "ES.Daily.AfternoonBull.ExtensionFade.v1" => 330,
            "ES.Daily.AfternoonBear.ExtensionShort.v1" => 375,
            _ => -1
        };
        if (minutes < 0 || activation.RthOpenUtc.Kind != DateTimeKind.Utc) return null;
        var end = activation.RthOpenUtc.AddMinutes(minutes);
        return end < activation.FlattenUtc ? end : activation.FlattenUtc;
    }

    public static DateTime? EntryWindowEnd(EsDailySessionActivation activation, EsDailyEntryDecision decision)
    {
        var end = EntryWindowEnd(activation, decision.Policy);
        if (decision.Policy == "ES.Daily.AfternoonBear.ExtensionShort.v1"
            && activation.RthOpenUtc.Kind == DateTimeKind.Utc && decision.SignalNs > 0)
        {
            var earlyEnd = activation.RthOpenUtc.AddMinutes(330);
            if (DateTime.UnixEpoch.AddTicks(decision.SignalNs / 100) < earlyEnd && end is { } windowEnd && windowEnd > earlyEnd) return earlyEnd;
        }
        return end;
    }
}
