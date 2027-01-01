using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
public sealed record EsDailyCommittedAuditRow(EsDailyAuditEvent Event,long Revision);
/// <summary>Reads existing committed source bytes. No evaluator, broker, event append or notifications are reachable.</summary>
public sealed class EsDailyCommittedAuditReader(IEventSourceActorDbReadContext source,int maximumRange=256)
{
    public int MaximumRange=>maximumRange>0?maximumRange:throw new ArgumentOutOfRangeException(nameof(maximumRange));
    public Task<string[]> StreamsAsync(string afterStream,int limit,CancellationToken token=default)
    {
        if(limit is <1 or >256)throw new ArgumentOutOfRangeException(nameof(limit));
        return source.ReadActorStreamNamesAsync(EsDailyAuditEventFactory.ActorName,afterStream,limit,token);
    }
    public async Task<IReadOnlyList<EsDailyCommittedAuditRow>> ReadAsync(string stream,long from,long through,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(from<1||through<from||through-from>=MaximumRange)throw new ArgumentOutOfRangeException(nameof(through));
        var window=await source.ReadAggregateCheckpointWindowAsync(stream,"EsDailySnapshotAudit.ReadModelOnly",token,through,0,from-1).ConfigureAwait(false);
        // SourceEvent rows intentionally carry SourceRevision=0 in the checkpoint SQL.
        // Only checkpoint rows use that column; source ownership is Event.StreamVersion.
        var rows=window.Rows.Where(r=>r.Kind==AggregateCheckpointRowKind.SourceEvent&&r.Event is not null).OrderBy(r=>r.Event!.StreamVersion).ToArray();
        if(rows.Length!=through-from+1||rows.Where((row,index)=>row.Event!.StreamVersion!=from+index).Any())throw new EsDailyProjectionGapException(stream,from,through);
        return rows.Select(row=>
        {
            var audit=Decode(row.Event!);
            if(audit.AggregateId!=stream)throw new InvalidDataException("Committed audit range has conflicting stream/revision ownership.");
            return new EsDailyCommittedAuditRow(audit,row.Event!.StreamVersion);
        }).ToArray();
    }
    public async Task<long> RevisionAsync(EsDailyAuditEvent audit,CancellationToken token)
    {
        var rows=await source.FindAggregateEventsAsync(audit.AggregateId,audit.CommandId,token).ConfigureAwait(false);
        if(rows.Count>maximumRange)throw new InvalidDataException("Committed command outcome exceeds declared audit lookup bound.");
        var original=rows.Select(row=>(Row:row,Event:Decode(row))).SingleOrDefault(x=>x.Event.Id==audit.Id);
        if(original.Event is null||original.Event.PayloadSha256!=audit.PayloadSha256)throw new InvalidDataException("Audit source absent or conflicting in committed event store.");
        return original.Row.StreamVersion;
    }
    static EsDailyAuditEvent Decode(EventStreamReadModel row)
    {
        var type=row.EventTypeName;
        bool Is<T>()=>type==typeof(T).Name||type==typeof(T).FullName||type==typeof(T).AssemblyQualifiedName;
        EsDailyAuditEvent? result=Is<EsDailyStrategySignalDecisionRecordedEvent>()?EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategySignalDecisionRecordedEvent>(row.EventVersion,row.EventData):
            Is<EsDailyStrategyPipelineDecisionRecordedEvent>()?EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategyPipelineDecisionRecordedEvent>(row.EventVersion,row.EventData):
            Is<EsDailyStrategyEvaluationFinalizedEvent>()?EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategyEvaluationFinalizedEvent>(row.EventVersion,row.EventData):
            Is<EsDailyStrategyEvaluationIncidentRecordedEvent>()?EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategyEvaluationIncidentRecordedEvent>(row.EventVersion,row.EventData):
            Is<EsDailyStrategySelectionGroupResolvedEvent>()?EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategySelectionGroupResolvedEvent>(row.EventVersion,row.EventData):throw new NotSupportedException("Source stream contains an unsupported event identity; no strategy execution is allowed.");
        return result is null?throw new InvalidDataException("Committed audit event payload is empty."):result with{EventId=row.EventVersion};
    }
}
