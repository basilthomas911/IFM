using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;

/// <summary>Existing event framework envelope. Exact typed JSON bytes are immutable source evidence.</summary>
[MessagePackObject]
[Union(0,typeof(EsDailyStrategySignalDecisionRecordedEvent))]
[Union(1,typeof(EsDailyStrategyPipelineDecisionRecordedEvent))]
[Union(2,typeof(EsDailyStrategyEvaluationFinalizedEvent))]
[Union(3,typeof(EsDailyStrategyEvaluationIncidentRecordedEvent))]
[Union(4,typeof(EsDailyStrategySelectionGroupResolvedEvent))]
public abstract record EsDailyAuditEvent:DomainEvent
{
    [Key(8)]public ImmutableArray<byte> PayloadUtf8 {get;init;}=[];
    [Key(9)]public string PayloadSha256 {get;init;}="";
    [Key(10)]public string PayloadSchemaName {get;init;}="";
    public JsonDocument ReadPayload(EsDailyCanonicalLimits limits)
    {
        if(PayloadUtf8.IsDefault||PayloadUtf8.Length>limits.MaxBytes)throw new InvalidDataException("Audit payload bounds exceeded.");
        var bytes=PayloadUtf8.ToArray();
        if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=PayloadSha256)throw new InvalidDataException("Audit payload hash conflict.");
        _=new System.Text.UTF8Encoding(false,true).GetCharCount(bytes);
        var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=limits.MaxDepth});
        // Unknown committed schema bytes remain readable evidence. Typed interpretation
        // and canonical validation occur only after the supported schema is selected.
        return document;
    }
}
[MessagePackObject]public sealed record EsDailyStrategySignalDecisionRecordedEvent:EsDailyAuditEvent;
[MessagePackObject]public sealed record EsDailyStrategyPipelineDecisionRecordedEvent:EsDailyAuditEvent;
[MessagePackObject]public sealed record EsDailyStrategyEvaluationFinalizedEvent:EsDailyAuditEvent;
[MessagePackObject]public sealed record EsDailyStrategyEvaluationIncidentRecordedEvent:EsDailyAuditEvent;
[MessagePackObject]public sealed record EsDailyStrategySelectionGroupResolvedEvent:EsDailyAuditEvent;

public static class EsDailyAuditEventFactory
{
    public const string ActorName="EsDailyStrategyAudit";
    public const string StreamPrefix="Command.EsDailyStrategyAudit.";
    // Existing event-store discovery requires Command.Actor.single-token-entity.
    // UTF-8 hex is an explicit lossless transport mapping, never a truncated UUID.
    public static string StreamForGroup(string groupId)=>StreamPrefix+Convert.ToHexStringLower(new System.Text.UTF8Encoding(false,true).GetBytes(groupId));
    public static EsDailyAuditEvent Create(object payload,Guid eventIdentity,Guid appendOperationId,string stream,string entityId,DateTime recordedUtc,EsDailyCanonicalLimits limits)
    {
        EsDailyAuditEvent source=payload switch
        {
            EsDailyStrategySignalDecisionRecorded=>new EsDailyStrategySignalDecisionRecordedEvent(),
            EsDailyStrategyPipelineDecisionRecorded=>new EsDailyStrategyPipelineDecisionRecordedEvent(),
            EsDailyStrategyCompactPipelineDecisionRecorded=>new EsDailyStrategyPipelineDecisionRecordedEvent(),
            EsDailyStrategyEvaluationFinalized=>new EsDailyStrategyEvaluationFinalizedEvent(),
            EsDailyStrategyEvaluationIncidentRecorded=>new EsDailyStrategyEvaluationIncidentRecordedEvent(),
            EsDailyStrategySelectionGroupResolved=>new EsDailyStrategySelectionGroupResolvedEvent(),
            _=>throw new NotSupportedException("Unknown ES/Daily audit payload type.")
        };
        var bytes=JsonSerializer.SerializeToUtf8Bytes(payload,payload.GetType(),EsDailySnapshotJson.CreateOptions());
        if(bytes.Length>limits.MaxBytes)throw new InvalidDataException("Audit payload bounds exceeded.");
        using var document=JsonDocument.Parse(bytes);var name=document.RootElement.GetProperty("schema").GetProperty("name").GetString()!;
        if(!Guid.TryParse(document.RootElement.GetProperty("eventId").GetString(),out var payloadId)||payloadId!=eventIdentity)throw new InvalidDataException("Payload event identity must equal the existing framework event identity.");
        _=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(document.RootElement),limits);
        if(eventIdentity==Guid.Empty||appendOperationId==Guid.Empty||!stream.StartsWith(StreamPrefix,StringComparison.Ordinal)||stream.Length==StreamPrefix.Length||stream[StreamPrefix.Length..].Any(c=>!(c is >= '0' and <= '9' or >= 'a' and <= 'f')))throw new ArgumentException("Actual event/append-operation identity and dedicated single-token audit stream required.");
        return source with{Id=eventIdentity,CommandId=appendOperationId,AggregateId=stream,EntityId=entityId,EventSource="EsDailyStrategyAudit",ReceivedOn=recordedUtc,
            Subject=new ActorSubject(ActorType.Event,ActorName,source.GetType().Name,entityId),PayloadUtf8=ImmutableArray.CreateRange(bytes),PayloadSha256=Convert.ToHexStringLower(SHA256.HashData(bytes)),PayloadSchemaName=name};
    }
}
