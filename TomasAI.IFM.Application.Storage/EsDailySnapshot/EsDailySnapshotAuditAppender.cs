using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
public sealed record EsDailyAuditAppendReceipt(bool? Committed,string? FailureCategory,string? Explanation,bool? ProjectionDeliveryAccepted=null,bool DeliveryAttempted=false);
/// <summary>Existing append convention, one attempt. Caller must never make evaluation depend on this receipt.</summary>
public sealed class EsDailySnapshotAuditAppender(IEventSourceActorDbWriteContext source,IEsDailyCommittedAuditDelivery delivery)
{
    public async Task<EsDailyAuditAppendReceipt> TryAppendAsync(EsDailyAuditEvent audit,CancellationToken token=default)
    {
        DomainEventCollection committed;
        try{committed=await source.SaveEventsAsync(audit.AggregateId,audit.CommandId,new DomainEventCollection([audit]),token).ConfigureAwait(false);}
        catch(Exception error){return new(null,error.GetType().Name,error.Message);} // An uncertain response never proves that no append committed.
        // The framework API can drop transient delivery under load. A returned call
        // proves an attempt, not queue admission or read-model completion.
        try{await delivery.PublishAsync(committed,token).ConfigureAwait(false);return new(true,null,null,null,true);}
        catch(Exception error){return new(true,error.GetType().Name,error.Message,null,true);} // Source commitment and projection delivery are separate facts.
    }
}
