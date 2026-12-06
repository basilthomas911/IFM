using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Durable post-commit handoff. Retry reads source receipts before attempting a new history revision.</summary>
public sealed class EsDailyHistorySessionHandoff(EsDailySourceReadStore store, IActorService actors)
{
    public async Task ForwardAsync(EsDailySessionHistoryCompletedEvent source, ProjectionExecutionContext execution)
    {
        if (source.Id == Guid.Empty || execution.EventId <= 0 || execution.StreamVersion <= 0)
            throw new InvalidOperationException("ES_DAILY.HISTORY_COMPLETION_NOT_COMMITTED");
        var id = source.EntityId.HistoryId;
        var proposed = source.Summary with { CompletionEventId = source.Id, CompletionEventLogId = execution.EventId,
            CompletionStreamVersion = execution.StreamVersion };
        for (var attempt = 0; attempt < 4; attempt++)
        {
            execution.CancellationToken.ThrowIfCancellationRequested();
            var current = await store.HistoryAsync(id, execution.CancellationToken).ConfigureAwait(false);
            var existing = current?.Sessions.SingleOrDefault(session => session.Date == proposed.Date);
            if (existing is not null)
            {
                if (AcceptEsDailyHistorySession.ContentHash(id, existing) != AcceptEsDailyHistorySession.ContentHash(id, proposed))
                    throw new InvalidOperationException("ES_DAILY.HISTORY_COMPLETION_CONFLICT");
                return;
            }
            var revision = current?.Revision ?? 0;
            var command = new AcceptEsDailyHistorySessionCommand
            {
                CommandId = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-history-handoff", source.Id.ToString("N"), revision.ToString(CultureInfo.InvariantCulture)),
                EntityId = id, ExpectedRevision = revision, Session = proposed,
                Subject = new(ActorType.Command, AcceptEsDailyHistorySessionCommand.Actor, AcceptEsDailyHistorySessionCommand.Verb, id.Format())
            };
            var result = await actors.RequestAsync<AcceptEsDailyHistorySessionCommand, EsDailyHistoryEntityId>(command, execution.CancellationToken).ConfigureAwait(false);
            if (result.Success) return;
            if (result.ErrorMessage?.Contains("ES_DAILY.HISTORY_REVISION_CONFLICT", StringComparison.Ordinal) != true)
                throw new InvalidOperationException($"ES_DAILY.HISTORY_HANDOFF_FAILED: {result.ErrorMessage}");
        }
        throw new InvalidOperationException("ES_DAILY.HISTORY_HANDOFF_REVISION_BUSY");
    }
}
