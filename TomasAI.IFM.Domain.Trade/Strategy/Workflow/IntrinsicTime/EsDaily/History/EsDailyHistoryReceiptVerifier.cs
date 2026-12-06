using TomasAI.IFM.Application.Serialization;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Checks exact committed session completion and stream identity before history admission.</summary>
public sealed class EsDailyHistoryReceiptVerifier(IEventSourceActorDbContext source)
{
    public async Task<bool> VerifyAsync(AcceptEsDailyHistorySessionCommand command, CancellationToken token = default)
    {
        var proposed = command.Session;
        if (!command.EntityId.IsValid || proposed.CompletionEventLogId <= 0) return false;
        var row = await source.GetEventLogByEventIdAsync(proposed.CompletionEventLogId, token).ConfigureAwait(false);
        if (row is null || row.StreamVersion != proposed.CompletionStreamVersion
            || row.ToDomainEvent() is not EsDailySessionHistoryCompletedEvent completed
            || completed.Id != proposed.CompletionEventId || completed.EventId != proposed.CompletionEventLogId
            || completed.EntityId.HistoryId != command.EntityId || completed.EntityId.Date != proposed.Date
            || completed.EntityId.Contract != proposed.Contract) return false;
        var stream = await source.GetEventStreamIdFromDbAsync(completed.EntityId.CommandStream).ConfigureAwait(false);
        if (stream is null || stream.EventStreamId != row.EventStreamId) return false;
        var expected = completed.Summary with
        {
            CompletionEventId = completed.Id, CompletionEventLogId = completed.EventId, CompletionStreamVersion = row.StreamVersion
        };
        return AcceptEsDailyHistorySession.ContentHash(command.EntityId, expected)
            == AcceptEsDailyHistorySession.ContentHash(command.EntityId, proposed);
    }
}
